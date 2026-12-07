using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Models.Common;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.Report;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Identity;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Leases;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Reporting;
using KiraTakip.Services.Spaces;
using KiraTakip.Tests.Integration.Security;
using KiraTakip.Tests.Integration.Spaces;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Charges;

// F4 G4 kabul testleri (analiz §5.5): Firma X tek sözleşme; A Blok Ofis 102 (32.000) + B Blok Depo 5 (5.000), KDV 0.
[Collection("Database collection")]
public sealed class F4AcceptanceTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private static readonly DateTime ReportToday = new(2026, 3, 1);
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 3, 15);
    private static readonly DateTime NewEnd = new(2030, 6, 30);

    private sealed record Blocks(Space RootA, Space RootB, Space Ofis102, Space Depo5);

    private sealed record Firma(
        Blocks Blocks, Tenant Tenant, string UserId, int StoreAccountId, int RentTypeId,
        Lease Lease, Charge Charge, ChargeLineItem Line, PaymentAllocation Payment);

    private async Task<Blocks> NewBlocksAsync(string suffix)
    {
        var rootA = await SpaceTestSeed.AddRootAsync(Ctx, $"A Blok {suffix}");
        var rootB = await SpaceTestSeed.AddRootAsync(Ctx, $"B Blok {suffix}");
        var ofis = await SpaceTestSeed.AddChildAsync(Ctx, rootA, $"Ofis 102 {suffix}", 80m);
        var depo = await SpaceTestSeed.AddChildAsync(Ctx, rootB, $"Depo 5 {suffix}", 50m);
        return new Blocks(rootA, rootB, ofis, depo);
    }

    // Firma X: tek sözleşme, tek aylık fatura (Ocak 2026), tek kalem; detaylar 32.000 + 5.000; 20.000 onaylı ödeme.
    private async Task<Firma> SeedFirmaAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"F4-{suffix}", Name = $"Firma X {suffix}" };
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = $"f4-{suffix}@test.local",
            NormalizedUserName = $"F4-{suffix}@TEST.LOCAL",
            Email = $"f4-{suffix}@test.local",
            NormalizedEmail = $"F4-{suffix}@TEST.LOCAL",
            EmailConfirmed = true,
            IsActive = true
        };
        Ctx.AddRange(tenant, user);
        await Ctx.SaveChangesAsync();
        var storeAccountId = await PaymentLineItemTestHelper.CreateStoreAccountAsync(Ctx);
        var rentTypeId = await Ctx.ChargeTypes.Where(type => type.Code == BorcTipiConsts.Kira).Select(type => type.Id).SingleAsync();
        var blocks = await NewBlocksAsync(suffix);

        var lease = new Lease
        {
            LeaseNo = $"F4-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = LeaseStatus.Active
        };
        Ctx.Leases.Add(lease);
        await Ctx.SaveChangesAsync();

        var leaseAreas = new List<LeaseArea>();
        foreach (var space in new[] { blocks.Ofis102, blocks.Depo5 })
        {
            var area = new LeaseArea
            {
                LeaseId = lease.Id, SpaceId = space.Id, RentedArea = space.Area,
                SnapshotCode = space.Code, SnapshotName = space.Name, SnapshotPath = space.Path, SnapshotArea = space.Area
            };
            Ctx.LeaseAreas.Add(area);
            await Ctx.SaveChangesAsync();
            leaseAreas.Add(area);
        }

        var charge = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            LeaseId = lease.Id,
            SourceType = ChargeSourceType.Lease,
            PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 1, 31),
            DueDate = new DateTime(2026, 1, 15),
            ExpectedAmount = 37000m,
            TotalAmount = 37000m,
            PaidAmount = 0m,
            Status = ChargeStatus.Pending
        };
        Ctx.Charges.Add(charge);
        await Ctx.SaveChangesAsync();

        var line = new ChargeLineItem
        {
            ChargeId = charge.Id, ChargeTypeId = rentTypeId, Description = "F4 kira kalemi",
            Amount = 37000m, KdvAmount = 0m, TotalAmount = 37000m, PaidAmount = 20000m,
            Details =
            [
                new ChargeLineItemDetail { LeaseAreaId = leaseAreas[0].Id, KdvRate = 0m, Amount = 32000m, KdvAmount = 0m },
                new ChargeLineItemDetail { LeaseAreaId = leaseAreas[1].Id, KdvRate = 0m, Amount = 5000m, KdvAmount = 0m }
            ]
        };
        Ctx.ChargeLineItems.Add(line);
        await Ctx.SaveChangesAsync();

        var payment = new PaymentAllocation
        {
            PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
            ChargeId = charge.Id,
            ChargeLineItemId = line.Id,
            StoreAccountId = storeAccountId,
            LeaseId = lease.Id,
            CreatedByUserId = user.Id,
            PaymentDate = new DateTime(2026, 2, 10),
            Amount = 20000m,
            PaymentChannel = PaymentChannel.Eft,
            PaymentSourceType = PaymentSourceType.Manual,
            Status = PaymentStatus.Approved,
            EntryDate = new DateTime(2026, 2, 10)
        };
        Ctx.PaymentAllocations.Add(payment);
        await Ctx.SaveChangesAsync();
        return new Firma(blocks, tenant, user.Id, storeAccountId, rentTypeId, lease, charge, line, payment);
    }

    private LeaseService LeaseSvc(Firma firma, PermissionScopeContext scope)
        => new LeaseServiceTestHarness(Ctx, scope).CreateService(firma.UserId);

    private ChargeService ChargeSvc(PermissionScopeContext scope)
        => new(
            new ChargeRepository(Ctx),
            new PaymentAllocationRepository(Ctx),
            new LeaseRepository(Ctx, TestBusinessClock.Create()),
            new ChargeLineItemRepository(Ctx),
            scope,
            new UnitOfWork(Ctx), TestBusinessClock.Create());

    private DocumentService DocumentSvc(PermissionScopeContext scope)
        => new(
            new DocumentRepository(Ctx), new DocumentContentRepository(Ctx), new DocumentTypeRepository(Ctx),
            new TenantRepository(Ctx, TestBusinessClock.Create()), new LeaseRepository(Ctx, TestBusinessClock.Create()),
            new PaymentAllocationRepository(Ctx),
            new PaymentTestDocumentAccessPolicy(), scope, new PaymentTestUserContext(), new UnitOfWork(Ctx), TestBusinessClock.Create());

    private PaymentService PaymentSvc(PermissionScopeContext scope)
        => new(
            new PaymentAllocationRepository(Ctx), new UnitOfWork(Ctx), ChargeSvc(scope), DocumentSvc(scope),
            new ChargeLineItemRepository(Ctx), new PaymentStoreResolver(new PaymentStoreRoutingRepository(Ctx)),
            new PaymentBusinessRules(), scope, TestBusinessClock.Create(), new TestOperationalPolicyProvider());

    private Task<MonthlyCollectionReportDto> ReportAsync(PermissionScopeContext scope)
        => new ReportService(
            new ChargeRepository(Ctx),
            new PaymentAllocationRepository(Ctx),
            new StoreRepository(Ctx),
            new ChargeTypeRepository(Ctx),
            scope).GetMonthlyCollectionReportAsync(new GetMonthlyCollectionReportInput(2026, ReportToday, null, null, null));

    private PaymentStoreRoutingService RoutingService()
    {
        var routingRepository = new PaymentStoreRoutingRepository(Ctx);
        var chargeTypeRepository = new ChargeTypeRepository(Ctx);
        var spaceRepository = new SpaceRepository(Ctx, TestBusinessClock.Create());
        var storeRepository = new StoreRepository(Ctx);
        var unitOfWork = new UnitOfWork(Ctx);
        var lockRepository = new SpaceLockRepository(Ctx);
        var spaceService = new SpaceService(
            spaceRepository, new SpaceTypeRepository(Ctx), lockRepository, new UserPermissionScopeRepository(Ctx),
            new NoOpScopeCacheInvalidator(), TestScopes.Global(), unitOfWork, new PaymentTestUserContext(),
            TestBusinessClock.Create(),
            SpaceTestServices.Occupancy(Ctx),
            new KiraTakip.Repositories.Reservations.ReservationRateOverrideRepository(Ctx));
        var rules = new PaymentStoreRoutingBusinessRules(
            chargeTypeRepository, spaceRepository, storeRepository, routingRepository, TestScopes.Global(),
            TestBusinessClock.Create());
        return new PaymentStoreRoutingService(
            routingRepository, chargeTypeRepository, spaceService, storeRepository, rules, lockRepository, unitOfWork,
            new SqlServerUniqueConstraintViolationDetector(), TestScopes.Global(), new TestOperationalPolicyProvider());
    }

    private async Task<int> AddStoreAsync(string tag)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var store = new Store { Name = $"F4 Mağaza {tag} {suffix}", Code = $"F4_{tag}_{suffix}", IsActive = true };
        store.Accounts.Add(new StoreAccount
        {
            ProviderCode = PaymentProviderCodes.Paratika,
            Currency = CurrencyCodes.Try,
            MerchantId = $"F4-{suffix}",
            MerchantUser = "test-user",
            ProtectedMerchantPassword = "protected",
            ValidFrom = TestBusinessClock.Create().Now,
            IsActive = true
        });
        Ctx.Stores.Add(store);
        await Ctx.SaveChangesAsync();
        return store.Id;
    }

    private async Task AddRoutingAsync(int chargeTypeId, Space space, int storeId)
    {
        Ctx.PaymentStoreRoutings.Add(new PaymentStoreRouting
        {
            ChargeTypeId = chargeTypeId, SpaceId = space.Id, StoreId = storeId, IsActive = true
        });
        await Ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Ayse_OnlyBlockA_DoesNotSeeFirmaXLeaseChargeOrPayment_ButUserOfBothBlocksDoes()
    {
        var firma = await SeedFirmaAsync();

        foreach (var partial in new[] { TestScopes.For(firma.Blocks.RootA.Path), TestScopes.For(firma.Blocks.RootB.Path) })
        {
            var leaseService = LeaseSvc(firma, partial);
            Assert.DoesNotContain(firma.Lease.Id, (await leaseService.GetAllAsync(new GetLeasesInput())).Select(item => item.Id));
            var leasePage = await leaseService.GetPagedAsync(new GetPagedLeasesInput(new TableQuery { Size = 200, Q = firma.Lease.LeaseNo }));
            Assert.DoesNotContain(firma.Lease.Id, leasePage.Items.Select(item => item.Id));
            await ScopeAssert.RejectsAsync(
                () => leaseService.GetDetailsAsync(new GetLeaseDetailsInput(firma.Lease.Id)), ErrorType.Forbidden, "Lease.OutOfScope");

            var chargeService = ChargeSvc(partial);
            Assert.DoesNotContain(firma.Charge.Id, (await chargeService.GetListAsync(new GetChargesInput())).Select(item => item.Id));
            var chargePage = await chargeService.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 200, Q = firma.Tenant.Name }));
            Assert.DoesNotContain(firma.Charge.Id, chargePage.Items.Select(item => item.Id));
            await ScopeAssert.RejectsAsync(
                () => chargeService.GetDetailsAsync(new GetChargeDetailsInput(firma.Charge.Id)), ErrorType.Forbidden, "CHARGE_FORBIDDEN");

            var paymentService = PaymentSvc(partial);
            Assert.Null(await paymentService.GetByIdAsync(new GetPaymentByIdInput(firma.Payment.Id)));
            Assert.DoesNotContain(firma.Payment.Id, (await paymentService.GetAllAsync(new GetPaymentsInput())).Select(item => item.Id));
            var paymentPage = await paymentService.GetPagedAsync(new GetPagedPaymentsInput(new TableQuery { Size = 200, Q = firma.Tenant.Name }));
            Assert.DoesNotContain(firma.Payment.Id, paymentPage.Items.Select(item => item.Id));
        }

        foreach (var full in new[] { TestScopes.For(firma.Blocks.RootA.Path, firma.Blocks.RootB.Path), TestScopes.Global() })
        {
            var leaseService = LeaseSvc(firma, full);
            Assert.Equal(firma.Lease.Id, (await leaseService.GetDetailsAsync(new GetLeaseDetailsInput(firma.Lease.Id))).Id);
            var leasePage = await leaseService.GetPagedAsync(new GetPagedLeasesInput(new TableQuery { Size = 200, Q = firma.Lease.LeaseNo }));
            Assert.Contains(firma.Lease.Id, leasePage.Items.Select(item => item.Id));

            var chargeService = ChargeSvc(full);
            Assert.Equal(firma.Charge.Id, (await chargeService.GetDetailsAsync(new GetChargeDetailsInput(firma.Charge.Id)))!.Id);
            var chargePage = await chargeService.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 200, Q = firma.Tenant.Name }));
            Assert.Contains(firma.Charge.Id, chargePage.Items.Select(item => item.Id));

            var paymentService = PaymentSvc(full);
            Assert.NotNull(await paymentService.GetByIdAsync(new GetPaymentByIdInput(firma.Payment.Id)));
            var paymentPage = await paymentService.GetPagedAsync(new GetPagedPaymentsInput(new TableQuery { Size = 200, Q = firma.Tenant.Name }));
            Assert.Contains(firma.Payment.Id, paymentPage.Items.Select(item => item.Id));
        }
    }

    [Fact]
    public async Task Report_FirmaPaysTwentyThousand_SplitsByAreaShareAndGlobalTotalsGrowByWholeAmounts()
    {
        var globalBefore = await ReportAsync(TestScopes.Global());
        var firma = await SeedFirmaAsync();

        var a = await ReportAsync(TestScopes.For(firma.Blocks.RootA.Path));
        var b = await ReportAsync(TestScopes.For(firma.Blocks.RootB.Path));
        var globalAfter = await ReportAsync(TestScopes.Global());

        var januaryA = Assert.Single(a.Rows, row => row.Month == 1);
        Assert.Equal(32000m, januaryA.ExpectedAmount);
        Assert.Equal(17297.30m, januaryA.CollectedAmount);
        var januaryB = Assert.Single(b.Rows, row => row.Month == 1);
        Assert.Equal(5000m, januaryB.ExpectedAmount);
        Assert.Equal(2702.70m, januaryB.CollectedAmount);
        Assert.Equal(
            37000m, globalAfter.Rows.Sum(row => row.ExpectedAmount) - globalBefore.Rows.Sum(row => row.ExpectedAmount));
        Assert.Equal(
            20000m, globalAfter.Rows.Sum(row => row.CollectedAmount) - globalBefore.Rows.Sum(row => row.CollectedAmount));
    }

    [Fact]
    public async Task K35_BlockBRentRoutedToY_WhileGeneralRentIsX_IsRejectedAndNamesFirmaXLease()
    {
        var firma = await SeedFirmaAsync();
        var storeX = await AddStoreAsync("X");
        var storeY = await AddStoreAsync("Y");
        var general = await Ctx.PaymentStoreRoutings.FirstOrDefaultAsync(routing =>
            routing.ChargeTypeId == firma.RentTypeId && routing.SpaceId == null && routing.IsActive);
        if (general != null)
            general.StoreId = storeX;
        else
            Ctx.PaymentStoreRoutings.Add(new PaymentStoreRouting
            {
                ChargeTypeId = firma.RentTypeId, SpaceId = null, StoreId = storeX, IsActive = true
            });
        await Ctx.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            RoutingService().UpsertAsync(new(firma.RentTypeId, firma.Blocks.RootB.Id, storeY)));

        Assert.Equal(PaymentRoutingErrorCodes.SplitsLeases, exception.Code);
        Assert.Contains(firma.Lease.LeaseNo, exception.Message);
        Assert.False(await Ctx.PaymentStoreRoutings.AsNoTracking().AnyAsync(routing => routing.SpaceId == firma.Blocks.RootB.Id));
    }

    [Fact]
    public async Task K34_NewDraftOfBlocksAAndB_WithRentRoutedToXAndY_IsRejectedOnApproval()
    {
        var harness = new LeaseServiceTestHarness(Ctx);
        var seed = await harness.SeedAsync(area: 50);
        var blocks = await NewBlocksAsync(seed.Suffix);
        var storeX = await AddStoreAsync("X");
        var storeY = await AddStoreAsync("Y");
        await AddRoutingAsync(seed.RentChargeTypeId, blocks.RootA, storeX);
        await AddRoutingAsync(seed.RentChargeTypeId, blocks.RootB, storeY);
        var lease = await DraftAsync(harness, seed, blocks);

        var decisions = await ApprovalDecisions.ForLeaseAsync(Ctx, lease.Id);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => harness.CreateService(seed.ReviewerId).ApproveAsync(
            new ApproveLeaseInput(lease.Id, null, lease.RowVersion, seed.ReviewerId, decisions)));

        Assert.Equal(LeaseErrorCodes.StoreMismatch, exception.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    // F4P-02: onayda B alanı bu tipte kesilmediği için onay geçer; sonra B'ye ağaç tarifesi gelince uzatma reddedilir.
    [Fact]
    public async Task K34_Extension_IsRejectedWhenAreaBBecomesChargedForTypeRoutedToAnotherStore()
    {
        var harness = new LeaseServiceTestHarness(Ctx);
        var seed = await harness.SeedAsync(area: 50);
        var blocks = await NewBlocksAsync(seed.Suffix);
        var categoryId = await Ctx.Tenants.Where(tenant => tenant.Id == seed.TenantId)
            .Select(tenant => tenant.TenantCategoryId).SingleAsync();
        var aidat = new ChargeType
        {
            Code = $"F4A_{seed.Suffix}", Name = $"F4 Aidat {seed.Suffix}", Behavior = ChargeTypeBehavior.MonthlyFixed, SortOrder = 50
        };
        Ctx.ChargeTypes.Add(aidat);
        await Ctx.SaveChangesAsync();
        var storeX = await AddStoreAsync("X");
        var storeY = await AddStoreAsync("Y");
        await AddRoutingAsync(aidat.Id, blocks.Ofis102, storeX);
        await AddRoutingAsync(aidat.Id, blocks.Depo5, storeY);
        await SpaceTestSeed.AddRateAsync(Ctx, blocks.Ofis102, categoryId, aidat.Id, 500m, CalculationMethod.Fixed);
        var lease = await DraftAsync(harness, seed, blocks);

        var decisions = await ApprovalDecisions.ForLeaseAsync(Ctx, lease.Id);
        await harness.CreateService(seed.ReviewerId).ApproveAsync(
            new ApproveLeaseInput(lease.Id, null, lease.RowVersion, seed.ReviewerId, decisions));

        Assert.Equal(LeaseStatus.Active, lease.Status);
        var areas = await Ctx.LeaseAreas.AsNoTracking().Where(area => area.LeaseId == lease.Id).ToListAsync();
        var rows = await Ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == lease.Id && rate.ChargeTypeId == aidat.Id).ToListAsync();
        var areaOfis = areas.Single(area => area.SpaceId == blocks.Ofis102.Id);
        var areaDepo = areas.Single(area => area.SpaceId == blocks.Depo5.Id);
        Assert.NotEqual(LeaseRateSource.NotCharged, Assert.Single(rows, row => row.LeaseAreaId == areaOfis.Id).Source);
        Assert.Equal(LeaseRateSource.NotCharged, Assert.Single(rows, row => row.LeaseAreaId == areaDepo.Id).Source);

        await SpaceTestSeed.AddRateAsync(Ctx, blocks.Depo5, categoryId, aidat.Id, 300m, CalculationMethod.Fixed);
        await SpaceTestSeed.AddRateAsync(
            Ctx, blocks.Ofis102, categoryId, seed.RentChargeTypeId, 1200m, CalculationMethod.Fixed);
        await SpaceTestSeed.AddRateAsync(
            Ctx, blocks.Depo5, categoryId, seed.RentChargeTypeId, 1300m, CalculationMethod.Fixed);
        var extensionDecisions = await ExtensionDecisions.ForLeaseAsync(Ctx, lease.Id, NewEnd, null, []);

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            harness.CreateService(seed.ReviewerId).ExtendAsync(
                new(lease.Id, NewEnd, false, 0, null, null, false, [], extensionDecisions.ToArray())));

        Assert.Equal(LeaseErrorCodes.StoreMismatch, exception.Code);
        Assert.Equal(End, (await Ctx.Leases.AsNoTracking().SingleAsync(item => item.Id == lease.Id)).EndDate);
    }

    private async Task<Lease> DraftAsync(LeaseServiceTestHarness harness, LeaseServiceTestHarness.Seed seed, Blocks blocks)
    {
        var lease = await harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [blocks.Ofis102.Id, blocks.Depo5.Id], seed.TenantId, Start, End, DueDateRuleType.FixedDayOfMonth, 10,
            "F4 kabul testi", harness.Rates(seed), seed.ApplicantId));
        lease.CreatedBy = seed.ApplicantId;
        await Ctx.SaveChangesAsync();
        await Ctx.Entry(lease).ReloadAsync();
        await harness.AddAllRequiredDocumentsAsync(lease.Id);
        return lease;
    }
}
