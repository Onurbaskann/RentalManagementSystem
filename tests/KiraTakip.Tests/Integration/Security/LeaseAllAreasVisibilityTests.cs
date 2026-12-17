using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.BankTransaction;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.ManualCharge;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.TenantUser;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Banking;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Identity;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Banking;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Leases;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Spaces;
using KiraTakip.Services.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace KiraTakip.Tests.Integration.Security;

// F4 G1 (K32/K47): sözleşmeyi, faturasını ve ödemesini yalnız sözleşmenin TÜM alanları kapsamda olan görür.
[Collection("Database collection")]
public sealed class LeaseAllAreasVisibilityTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private sealed record MultiAreaSeed(Lease Lease, Charge Charge, PaymentAllocation Payment);

    private async Task<MultiAreaSeed> AddLeaseAsync(
        ScopeMatrix matrix,
        Tenant tenant,
        IReadOnlyList<Space> spaces,
        LeaseStatus status = LeaseStatus.Active)
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var lease = new Lease
        {
            LeaseNo = $"G1-{uid}",
            TenantId = tenant.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = status,
            Areas = spaces
                .Select(space => new LeaseArea { SpaceId = space.Id, RentedArea = 10m, SnapshotName = space.Name, SnapshotPath = space.Path })
                .ToList()
        };
        Ctx.Leases.Add(lease);
        await Ctx.SaveChangesAsync();

        var charge = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            SpaceId = null,
            LeaseId = lease.Id,
            SourceType = ChargeSourceType.Lease,
            PeriodStart = new DateTime(2026, 3, 1),
            PeriodEnd = new DateTime(2026, 3, 31),
            DueDate = new DateTime(2026, 4, 5),
            ExpectedAmount = 300m,
            TotalAmount = 300m,
            Status = ChargeStatus.Pending,
            LineItems =
            [
                new ChargeLineItem { ChargeTypeId = matrix.ChargeType.Id, Description = "G1 kalemi", Amount = 300m, TotalAmount = 300m }
            ]
        };
        Ctx.Charges.Add(charge);
        await Ctx.SaveChangesAsync();

        var payment = new PaymentAllocation
        {
            EntryDate = TestBusinessClock.Create().Now,
            PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
            ChargeId = charge.Id,
            ChargeLineItemId = charge.LineItems.Single().Id,
            StoreAccountId = matrix.StoreAccountId,
            LeaseId = lease.Id,
            CreatedByUserId = matrix.UserId,
            PaymentDate = new DateTime(2026, 3, 10),
            Amount = 100m,
            PaymentChannel = PaymentChannel.Eft,
            Status = PaymentStatus.PendingApproval
        };
        Ctx.PaymentAllocations.Add(payment);
        await Ctx.SaveChangesAsync();
        return new MultiAreaSeed(lease, charge, payment);
    }

    private async Task<Tenant> AddTenantAsync()
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"G1T-{uid}", Name = $"G1 Kiracı {uid}" };
        Ctx.Tenants.Add(tenant);
        await Ctx.SaveChangesAsync();
        return tenant;
    }

    private LeaseService LeaseSvc(ScopeMatrix matrix, PermissionScopeContext scope)
        => new LeaseServiceTestHarness(Ctx, scope).CreateService(matrix.UserId);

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
    {
        var unitOfWork = new UnitOfWork(Ctx);
        var paymentRepository = new PaymentAllocationRepository(Ctx);
        var lineItemRepository = new ChargeLineItemRepository(Ctx);
        return new PaymentService(
            paymentRepository, unitOfWork, ChargeSvc(scope), DocumentSvc(scope), lineItemRepository,
            new PaymentStoreResolver(new PaymentStoreRoutingRepository(Ctx)), new PaymentBusinessRules(), scope, TestBusinessClock.Create(), new TestOperationalPolicyProvider());
    }

    private BankTransactionService BankSvc(PermissionScopeContext scope)
        => new(new BankTransactionRepository(Ctx),
            new PaymentAllocationRepository(Ctx),
            new PaymentMatchRepository(Ctx),
            [new AkbankCsvParser()],
            new TestOperationalPolicyProvider(),
            new StoreRepository(Ctx),
            new StoreAccountRepository(Ctx),
            scope,
            new UnitOfWork(Ctx));

    private ManualChargeService ManualChargeSvc(PermissionScopeContext scope)
        => new(new ChargeRepository(Ctx),
            new LeaseRepository(Ctx, TestBusinessClock.Create()),
            new ChargeTypeRepository(Ctx),
            new SpaceRepository(Ctx, TestBusinessClock.Create()),
            new TenantRepository(Ctx, TestBusinessClock.Create()),
            scope,
            new SpaceLockRepository(Ctx),
            new UnitOfWork(Ctx));

    private TenantUserService TenantUserSvc(PermissionScopeContext scope)
        => new(
            new ApplicationUserRepository(Ctx),
            null!,
            new TenantRepository(Ctx, TestBusinessClock.Create()),
            new RoleRepository(Ctx),
            new UserRoleRepository(Ctx),
            new LeaseRepository(Ctx, TestBusinessClock.Create()),
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            new NoOpUserPermissionCacheInvalidator(),
            new UnitOfWork(Ctx),
            scope,
            new PaymentTestUserContext(),
            new TestCurrentUserPermissions(),
            new SpaceRepository(Ctx, TestBusinessClock.Create()),
            new SpaceScopeService(new SpaceRepository(Ctx, TestBusinessClock.Create())),
            NullLogger<TenantUserService>.Instance, TestBusinessClock.Create());

    private static PermissionScopeContext BothRoots(ScopeMatrix matrix) => TestScopes.For(matrix.RootA.Path, matrix.RootB.Path);

    [Fact]
    public async Task Lease_PartialScope_HiddenFromListDetailAndTenantHistory()
    {
        var matrix = await SeedAsync();
        var multi = await AddLeaseAsync(matrix, matrix.A1.Tenant, [matrix.ChildA1, matrix.RootB]);
        var service = LeaseSvc(matrix, matrix.ScopeA1());

        Assert.DoesNotContain(multi.Lease.Id, (await service.GetAllAsync(new GetLeasesInput())).Select(item => item.Id));
        var page = await service.GetPagedAsync(new GetPagedLeasesInput(new TableQuery { Size = 1000 }));
        Assert.DoesNotContain(multi.Lease.Id, page.Items.Select(item => item.Id));
        Assert.DoesNotContain(
            multi.Lease.Id,
            (await service.GetByTenantAsync(new GetLeasesByTenantInput(matrix.A1.Tenant.Id))).Select(item => item.Id));
        await ScopeAssert.RejectsAsync(
            () => service.GetDetailsAsync(new GetLeaseDetailsInput(multi.Lease.Id)), ErrorType.Forbidden, "Lease.OutOfScope");
        await ScopeAssert.RejectsAsync(
            () => service.GetTenantDetailsAsync(new GetTenantLeaseDetailsInput(multi.Lease.Id, matrix.A1.Tenant.Id)),
            ErrorType.NotFound, "TENANT_LEASE_NOT_FOUND");
        Assert.Contains(matrix.A1.Lease.Id, (await service.GetByTenantAsync(new GetLeasesByTenantInput(matrix.A1.Tenant.Id))).Select(item => item.Id));
    }

    [Fact]
    public async Task SameAreaLeases_MultiAreaLease_ListsLeasesOfEveryAreaExceptItself()
    {
        var matrix = await SeedAsync();
        var multi = await AddLeaseAsync(matrix, matrix.A1.Tenant, [matrix.ChildA1, matrix.RootB]);
        var onRootB = await AddLeaseAsync(matrix, await AddTenantAsync(), [matrix.RootB]);
        var onA2 = await AddLeaseAsync(matrix, await AddTenantAsync(), [matrix.ChildA2]);

        var ids = (await LeaseSvc(matrix, matrix.ScopeGlobal()).GetSameAreaLeasesAsync(new GetSameAreaLeasesInput(multi.Lease.Id)))
            .Select(item => item.Id)
            .ToList();

        Assert.Contains(matrix.A1.Lease.Id, ids);
        Assert.Contains(onRootB.Lease.Id, ids);
        Assert.DoesNotContain(multi.Lease.Id, ids);
        Assert.DoesNotContain(onA2.Lease.Id, ids);
    }

    [Fact]
    public async Task SameAreaLeases_PartialScope_HidesLeasesWithOutOfScopeAreas()
    {
        var matrix = await SeedAsync();
        var multi = await AddLeaseAsync(matrix, matrix.A1.Tenant, [matrix.ChildA1, matrix.RootB]);
        var sameArea = await AddLeaseAsync(matrix, await AddTenantAsync(), [matrix.ChildA1]);
        var service = LeaseSvc(matrix, matrix.ScopeA1());

        var ids = (await service.GetSameAreaLeasesAsync(new GetSameAreaLeasesInput(matrix.A1.Lease.Id)))
            .Select(item => item.Id)
            .ToList();

        Assert.Contains(sameArea.Lease.Id, ids);
        Assert.DoesNotContain(multi.Lease.Id, ids);
        await ScopeAssert.RejectsAsync(
            () => service.GetSameAreaLeasesAsync(new GetSameAreaLeasesInput(multi.Lease.Id)), ErrorType.Forbidden, "Lease.OutOfScope");
    }

    [Fact]
    public async Task Lease_FullScopeAndGlobal_SeeLeaseWithAllItsAreas()
    {
        var matrix = await SeedAsync();
        var multi = await AddLeaseAsync(matrix, matrix.A1.Tenant, [matrix.ChildA1, matrix.RootB]);

        foreach (var scope in new[] { BothRoots(matrix), matrix.ScopeGlobal() })
        {
            var service = LeaseSvc(matrix, scope);
            Assert.Equal(multi.Lease.Id, (await service.GetDetailsAsync(new GetLeaseDetailsInput(multi.Lease.Id))).Id);
            var page = await service.GetPagedAsync(new GetPagedLeasesInput(new TableQuery { Size = 1000 }));
            Assert.Contains(multi.Lease.Id, page.Items.Select(item => item.Id));
        }
    }

    [Fact]
    public async Task Lease_WithoutAreas_VisibleOnlyToGlobalUser()
    {
        var matrix = await SeedAsync();
        var empty = await AddLeaseAsync(matrix, matrix.A1.Tenant, []);

        await ScopeAssert.RejectsAsync(
            () => LeaseSvc(matrix, BothRoots(matrix)).GetDetailsAsync(new GetLeaseDetailsInput(empty.Lease.Id)),
            ErrorType.Forbidden, "Lease.OutOfScope");
        Assert.DoesNotContain(
            empty.Lease.Id,
            (await LeaseSvc(matrix, BothRoots(matrix)).GetAllAsync(new GetLeasesInput())).Select(item => item.Id));
        Assert.Equal(
            empty.Lease.Id,
            (await LeaseSvc(matrix, matrix.ScopeGlobal()).GetDetailsAsync(new GetLeaseDetailsInput(empty.Lease.Id))).Id);
    }

    [Fact]
    public async Task Charge_PartialScope_HiddenFromListDetailAndTenantDetail_FullScopeSees()
    {
        var matrix = await SeedAsync();
        var multi = await AddLeaseAsync(matrix, matrix.A1.Tenant, [matrix.ChildA1, matrix.RootB]);
        var partial = ChargeSvc(matrix.ScopeA());

        Assert.DoesNotContain(multi.Charge.Id, (await partial.GetListAsync(new GetChargesInput())).Select(item => item.Id));
        var page = await partial.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 1000 }));
        Assert.DoesNotContain(multi.Charge.Id, page.Items.Select(item => item.Id));
        await ScopeAssert.RejectsAsync(
            () => partial.GetDetailsAsync(new GetChargeDetailsInput(multi.Charge.Id)), ErrorType.Forbidden, "CHARGE_FORBIDDEN");
        await ScopeAssert.RejectsAsync(
            () => partial.GetTenantDetailsAsync(new GetTenantChargeDetailsInput(multi.Charge.Id, matrix.A1.Tenant.Id)),
            ErrorType.NotFound, "TENANT_CHARGE_NOT_FOUND");

        foreach (var scope in new[] { BothRoots(matrix), matrix.ScopeGlobal() })
        {
            var full = ChargeSvc(scope);
            Assert.Equal(multi.Charge.Id, (await full.GetDetailsAsync(new GetChargeDetailsInput(multi.Charge.Id)))!.Id);
            Assert.Contains(multi.Charge.Id, (await full.GetListAsync(new GetChargesInput())).Select(item => item.Id));
        }
    }

    [Fact]
    public async Task Payment_PartialScope_HiddenFromListAndDetail_FullScopeSees()
    {
        var matrix = await SeedAsync();
        var multi = await AddLeaseAsync(matrix, matrix.A1.Tenant, [matrix.ChildA1, matrix.RootB]);
        var partial = PaymentSvc(matrix.ScopeA());

        Assert.Null(await partial.GetByIdAsync(new GetPaymentByIdInput(multi.Payment.Id)));
        Assert.DoesNotContain(multi.Payment.Id, (await partial.GetAllAsync(new GetPaymentsInput())).Select(item => item.Id));
        var page = await partial.GetPagedAsync(new GetPagedPaymentsInput(new TableQuery { Size = 1000 }));
        Assert.DoesNotContain(multi.Payment.Id, page.Items.Select(item => item.Id));

        var full = PaymentSvc(BothRoots(matrix));
        Assert.NotNull(await full.GetByIdAsync(new GetPaymentByIdInput(multi.Payment.Id)));
        Assert.Contains(multi.Payment.Id, (await full.GetAllAsync(new GetPaymentsInput())).Select(item => item.Id));
        Assert.NotNull(await PaymentSvc(matrix.ScopeGlobal()).GetByIdAsync(new GetPaymentByIdInput(multi.Payment.Id)));
    }

    [Fact]
    public async Task BankTransaction_MatchedToPartialScopePayment_IsHidden()
    {
        var matrix = await SeedAsync();
        var multi = await AddLeaseAsync(matrix, matrix.A1.Tenant, [matrix.ChildA1, matrix.RootB]);
        var transaction = new BankTransaction
        {
            BankCode = "AKBANK",
            TransactionAmount = 100m,
            TransactionDate = new DateTime(2026, 3, 10),
            Description = "G1 hareketi",
            StoreAccountId = matrix.StoreAccountId,
            MatchStatus = BankMatchStatus.ManuallyMatched
        };
        Ctx.BankTransactions.Add(transaction);
        await Ctx.SaveChangesAsync();
        Ctx.PaymentMatches.Add(new PaymentMatch
        {
            PaymentAllocationId = multi.Payment.Id,
            BankTransactionId = transaction.Id,
            MatchType = KiraTakip.Models.Enums.MatchType.Manual
        });
        await Ctx.SaveChangesAsync();

        Assert.Null(await BankSvc(matrix.ScopeA()).GetByIdAsync(new GetBankTransactionByIdInput(transaction.Id)));
        Assert.DoesNotContain(
            transaction.Id,
            (await BankSvc(matrix.ScopeA()).GetAllAsync(new GetBankTransactionsInput())).Select(item => item.Id));
        Assert.NotNull(await BankSvc(BothRoots(matrix)).GetByIdAsync(new GetBankTransactionByIdInput(transaction.Id)));
        Assert.NotNull(await BankSvc(matrix.ScopeGlobal()).GetByIdAsync(new GetBankTransactionByIdInput(transaction.Id)));
    }

    [Fact]
    public async Task Document_LeaseOwnerWithPartialScope_ListUploadAndDownloadAreRejected()
    {
        var matrix = await SeedAsync();
        var multi = await AddLeaseAsync(matrix, matrix.A1.Tenant, [matrix.ChildA1, matrix.RootB]);
        var type = new DocumentType
        {
            Code = $"G1D-{Guid.NewGuid():N}"[..20],
            Name = "G1 belge türü",
            TargetEntity = DocumentOwnerType.Lease,
            AllowedExtensions = "pdf",
            MaxSizeMb = 1
        };
        Ctx.DocumentTypes.Add(type);
        await Ctx.SaveChangesAsync();
        var upload = new UploadDocumentInput(DocumentOwnerType.Lease, multi.Lease.Id, type.Id, "a.pdf", "application/pdf", [1, 2, 3]);

        await DocumentSvc(BothRoots(matrix)).UploadAsync(upload);
        var document = Assert.Single(await DocumentSvc(BothRoots(matrix)).GetListAsync(
            new GetDocumentsInput(DocumentOwnerType.Lease, multi.Lease.Id)));

        var partial = DocumentSvc(matrix.ScopeA());
        await ScopeAssert.RejectsAsync(
            () => partial.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Lease, multi.Lease.Id)),
            ErrorType.Forbidden, "Document.OutOfScope");
        await ScopeAssert.RejectsAsync(() => partial.UploadAsync(upload), ErrorType.Forbidden, "Document.OutOfScope");
        await ScopeAssert.RejectsAsync(
            () => partial.DownloadAsync(new DownloadDocumentInput(document.Id)), ErrorType.Forbidden, "Document.OutOfScope");
        var lists = await partial.GetListsAsync(new GetDocumentsForOwnersInput(DocumentOwnerType.Lease, [multi.Lease.Id]));
        Assert.Empty(lists[multi.Lease.Id]);
    }

    [Fact]
    public async Task Writes_PartialScope_ExtendTerminateAndManualChargeAreRejected()
    {
        var matrix = await SeedAsync();
        var multi = await AddLeaseAsync(matrix, matrix.A1.Tenant, [matrix.ChildA1, matrix.RootB]);
        var service = LeaseSvc(matrix, matrix.ScopeA());

        await ScopeAssert.RejectsAsync(
            () => service.ExtendAsync(new ExtendLeaseInput(multi.Lease.Id, new DateTime(2027, 6, 30), false, 0, null, null, [])),
            ErrorType.Forbidden, "Lease.OutOfScope");
        await ScopeAssert.RejectsAsync(
            () => service.TerminateAsync(new TerminateLeaseInput(multi.Lease.Id, new DateTime(2026, 6, 1), "Yetkisiz fesih", null)),
            ErrorType.Forbidden, "Lease.OutOfScope");
        Assert.Equal(LeaseStatus.Active, Ctx.Leases.AsNoTracking().Single(lease => lease.Id == multi.Lease.Id).Status);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => ManualChargeSvc(matrix.ScopeA()).CreateAsync(
            new CreateManualChargeInput(
                matrix.A1.Tenant.Id, multi.Lease.Id, matrix.ChildA1.Id, matrix.ChargeType.Id, "Yetkisiz borç", 10m, false, 0m,
                new DateTime(2026, 7, 1), null)));
        Assert.Equal("MANUAL_CHARGE_LEASE_NOT_FOUND", exception.Code);
    }

    [Fact]
    public async Task TenantCard_StaysVisibleButHidesLeaseAndChargeListsOfPartialLease()
    {
        var matrix = await SeedAsync();
        var tenant = await AddTenantAsync();
        var multi = await AddLeaseAsync(matrix, tenant, [matrix.ChildA1, matrix.RootB]);
        var scope = matrix.ScopeA();

        Assert.True(await new TenantRepository(Ctx, TestBusinessClock.Create()).IsInScopeAsync(tenant.Id, scope.SpaceScope));
        Assert.Empty(await LeaseSvc(matrix, scope).GetByTenantAsync(new GetLeasesByTenantInput(tenant.Id)));
        Assert.DoesNotContain(multi.Charge.Id, (await ChargeSvc(scope).GetListAsync(new GetChargesInput())).Select(item => item.Id));
        Assert.Empty(await new LeaseRepository(Ctx, TestBusinessClock.Create()).GetTenantLeaseCoverageAsync(tenant.Id, scope.SpaceScope));
    }

    [Fact]
    public async Task Filter_SpaceId_AnyArea_StillFindsPartialLeaseChargeForGlobalUser()
    {
        var matrix = await SeedAsync();
        var multi = await AddLeaseAsync(matrix, matrix.A1.Tenant, [matrix.ChildA1, matrix.RootB]);

        var page = await new ChargeRepository(Ctx).GetPagedListAsync(
            new TableQuery { Size = 1000 }, null, matrix.ScopeGlobal().SpaceScope, matrix.ChildA1.Id);

        Assert.Contains(multi.Charge.Id, page.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task InviteData_LeaseCoverage_ListsVisibleMultiAreaLeasesIncludingClosedOnes()
    {
        var matrix = await SeedAsync();
        var tenant = await AddTenantAsync();
        var open = await AddLeaseAsync(matrix, tenant, [matrix.ChildA1, matrix.ChildA2]);
        var closedWithDebt = await AddLeaseAsync(matrix, tenant, [matrix.ChildA1, matrix.ChildA2], LeaseStatus.Ended);
        var hiddenFromActor = await AddLeaseAsync(matrix, tenant, [matrix.ChildA1, matrix.RootB]);
        var singleArea = await AddLeaseAsync(matrix, tenant, [matrix.ChildA1]);

        var data = await TenantUserSvc(matrix.ScopeA()).GetInviteDataAsync(new GetInviteDataInput(tenant.Id));

        Assert.Equal(
            new[] { open.Lease.LeaseNo, closedWithDebt.Lease.LeaseNo }.Order(),
            data.LeaseCoverage.Select(item => item.LeaseNo).Order());
        Assert.All(
            data.LeaseCoverage,
            item => Assert.Equal(
                new[] { matrix.ChildA1.Id, matrix.ChildA2.Id },
                item.AreaCoveredBy.Select(covered => Assert.Single(covered)).Order()));
        Assert.DoesNotContain(data.LeaseCoverage, item => item.LeaseNo == hiddenFromActor.Lease.LeaseNo);
        Assert.DoesNotContain(data.LeaseCoverage, item => item.LeaseNo == singleArea.Lease.LeaseNo);
        Assert.Contains(data.Spaces, space => space.Id == matrix.ChildA1.Id);
    }

    [Fact]
    public async Task InviteData_LeaseCoverage_AncestorOptionIsListedAsCoveringItsDescendantArea()
    {
        var matrix = await SeedAsync();
        var tenant = await AddTenantAsync();
        var target = await AddLeaseAsync(matrix, tenant, [matrix.ChildA1, matrix.ChildA2]);
        await AddLeaseAsync(matrix, tenant, [matrix.RootA]);

        var data = await TenantUserSvc(matrix.ScopeA()).GetInviteDataAsync(new GetInviteDataInput(tenant.Id));

        Assert.Contains(data.Spaces, space => space.Id == matrix.RootA.Id);
        var coverage = Assert.Single(data.LeaseCoverage, item => item.LeaseNo == target.Lease.LeaseNo);
        Assert.Equal(2, coverage.AreaCoveredBy.Count);
        Assert.Contains(coverage.AreaCoveredBy, covered => covered.Order().SequenceEqual(new[] { matrix.RootA.Id, matrix.ChildA1.Id }.Order()));
        Assert.Contains(coverage.AreaCoveredBy, covered => covered.Order().SequenceEqual(new[] { matrix.RootA.Id, matrix.ChildA2.Id }.Order()));
    }

    [Fact]
    public async Task LeaseCoverage_AncestorScopeCoversDescendantLease_SiblingBranchAndOtherRootDoNot()
    {
        var matrix = await SeedAsync();
        var tenant = await AddTenantAsync();
        var descendants = await AddLeaseAsync(matrix, tenant, [matrix.ChildA1, matrix.ChildA2]);
        var repository = new LeaseRepository(Ctx, TestBusinessClock.Create());

        var ancestorView = await repository.GetTenantLeaseCoverageAsync(tenant.Id, matrix.ScopeA().SpaceScope);
        Assert.Equal(
            new[] { descendants.Lease.LeaseNo },
            ancestorView.Select(item => item.LeaseNo));

        var siblingView = await repository.GetTenantLeaseCoverageAsync(tenant.Id, matrix.ScopeA1().SpaceScope);
        Assert.Empty(siblingView);

        var otherRootView = await repository.GetTenantLeaseCoverageAsync(tenant.Id, matrix.ScopeB().SpaceScope);
        Assert.Empty(otherRootView);
    }
}
