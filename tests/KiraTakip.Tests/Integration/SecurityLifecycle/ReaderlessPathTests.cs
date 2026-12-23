using KiraTakip.Data;
using KiraTakip.Infrastructure.Payments;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.OnlinePayment;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.Reservation;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Models.Settings;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Reservations;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests.Integration.SecurityLifecycle;

/// <summary>
/// Arka plan, seed ve anonim (callback) yolları kapsam reader'ını okumaz. Üretim DI'sından, hiç başlatılmamış
/// (fail-closed) reader'lı bir scope çözülür; reader okunursa InvalidOperationException ile test düşer.
/// </summary>
[Collection("Database collection")]
public class ReaderlessPathTests : IDisposable
{
    private readonly DatabaseFixture _fixture;
    private readonly LifecycleHost _host;
    private readonly IServiceScope _scope;
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly string _suffix = LifecycleData.NewSuffix();
    private readonly StoreAccountCredentialProtector _protector = new(new EphemeralDataProtectionProvider());

    public ReaderlessPathTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        _host = LifecycleHost.Create(fixture);
        _scope = _host.NewScope();
        _ctx = _scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        _tx = _ctx.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _scope.Dispose();
        _host.Dispose();
    }

    private void AssertReaderIsUninitialized()
    {
        Assert.Null(_scope.ServiceProvider.GetRequiredService<IPermissionScopeInitializer>().InitializedUserId);
        var reader = _scope.ServiceProvider.GetRequiredService<IPermissionScopeReader>();
        Assert.Throws<InvalidOperationException>(() => reader.GlobalAccess);
    }

    private async Task<Tenant> AddTenantAsync(string label)
    {
        var tenant = new Tenant
        {
            TenantCategory = TestTenantCategory.New(),
            TenantNo = $"RL{label}-{_suffix}",
            Name = $"Reader'sız Kiracı {label} {_suffix}"
        };
        _ctx.Tenants.Add(tenant);
        await _ctx.SaveChangesAsync();
        return tenant;
    }

    [Fact]
    public async Task LeaseExpiration_UninitializedReader_ExpiresPastLease()
    {
        var tenant = await AddTenantAsync("L");
        var space = await SpaceTestSeed.AddRootAsync(_ctx, $"Sona Erme Alanı {_suffix}", 50m);
        var lease = new Lease
        {
            LeaseNo = $"RL-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            Status = LeaseStatus.Active,
            StartDate = DateTime.Today.AddMonths(-6),
            EndDate = DateTime.Today.AddDays(-1),
            Areas = [new LeaseArea { SpaceId = space.Id, RentedArea = 50m, SnapshotPath = space.Path }]
        };
        _ctx.Leases.Add(lease);
        await _ctx.SaveChangesAsync();
        AssertReaderIsUninitialized();

        var service = _scope.ServiceProvider.GetRequiredService<ILeaseExpirationService>();
        Assert.Contains(lease.Id, await service.FindCandidatesAsync(new FindLeaseExpirationCandidatesInput(1000)));
        Assert.True(await service.ExpireAsync(new ExpireLeaseInput(lease.Id)));

        await _ctx.Entry(lease).ReloadAsync();
        Assert.Equal(LeaseStatus.Ended, lease.Status);
    }

    [Fact]
    public async Task ReservationCompletion_UninitializedReader_CompletesPastReservation()
    {
        var tenant = await AddTenantAsync("R");
        var chargeType = new ChargeType
        {
            Name = $"Reader'sız Borç Tipi {_suffix}",
            Code = $"RLCT_{_suffix}",
            IsActive = true,
            Behavior = ChargeTypeBehavior.UserManual
        };
        _ctx.ChargeTypes.Add(chargeType);
        await _ctx.SaveChangesAsync();
        var parent = await SpaceTestSeed.AddRootAsync(_ctx, $"Tamamlama Kök {_suffix}");
        var hall = await SpaceTestSeed.AddChildAsync(_ctx, parent, $"Salon {_suffix}", 20m);
        hall.Usage = SpaceUsage.Reservable;
        await _ctx.SaveChangesAsync();
        var end = DateTime.Now.AddDays(-2);
        var reservation = new Reservation
        {
            ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
            SpaceId = hall.Id,
            ChargeTypeId = chargeType.Id,
            TenantId = tenant.Id,
            StartDate = end.AddHours(-1),
            EndDate = end,
            TotalDurationMinutes = 60,
            Status = ReservationStatus.Confirmed,
            Title = "Reader'sız tamamlama"
        };
        _ctx.Reservations.Add(reservation);
        await _ctx.SaveChangesAsync();
        AssertReaderIsUninitialized();

        IReservationCompletionService service = new ReservationCompletionService(
            new ReservationRepository(_ctx),
            ReservationBusinessRulesTestFactory.Create(DateTimeOffset.UtcNow, null, TestScopes.Uninitialized()),
            ReservationBusinessRulesTestFactory.CreatePolicyProvider(
                new ReservationPolicySettings { CompletionGraceMinutes = 15 }),
            new UnitOfWork(_ctx),
            new KiraTakip.Repositories.Spaces.SpaceLockRepository(_ctx));
        Assert.Contains(reservation.Id, await service.FindCandidatesAsync(new FindReservationCompletionCandidatesInput(1000)));
        Assert.True(await service.CompleteAsync(new CompleteReservationInput(reservation.Id)));

        await _ctx.Entry(reservation).ReloadAsync();
        Assert.Equal(ReservationStatus.Completed, reservation.Status);
    }

    [Fact]
    public async Task ChargeGeneration_UninitializedReader_GeneratesAndRegeneratesForLease()
    {
        var fee = new ChargeType { Name = "Aidat", Code = $"RLAIDAT_{_suffix}", Behavior = ChargeTypeBehavior.MonthlyFixed };
        var category = new Category { Type = CategoryType.Tenant, Name = "Kategori", Code = $"RLKAT_{_suffix}" };
        _ctx.ChargeTypes.Add(fee);
        _ctx.Kategoriler.Add(category);
        await _ctx.SaveChangesAsync();
        var parent = await SpaceTestSeed.AddRootAsync(_ctx, $"Tahakkuk Kök {_suffix}");
        var space = await SpaceTestSeed.AddChildAsync(_ctx, parent, $"Tahakkuk Alanı {_suffix}", 60m);
        await SpaceTestSeed.AddRateAsync(_ctx, parent, category.Id, fee.Id, 6000m, CalculationMethod.Fixed, 20);
        var tenant = new Tenant
        {
            TenantNo = $"RLG{Guid.NewGuid():N}"[..12],
            Name = $"Tahakkuk Kiracı {_suffix}",
            TenantCategoryId = category.Id
        };
        _ctx.Tenants.Add(tenant);
        await _ctx.SaveChangesAsync();
        var lease = new Lease
        {
            LeaseNo = $"RL-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 1, 31),
            Status = LeaseStatus.Active
        };
        _ctx.Leases.Add(lease);
        await _ctx.SaveChangesAsync();
        _ctx.LeaseAreas.Add(new LeaseArea
        {
            LeaseId = lease.Id,
            SpaceId = space.Id,
            RentedArea = 60m,
            SnapshotPath = space.Path
        });
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        AssertReaderIsUninitialized();

        await _scope.ServiceProvider.GetRequiredService<KiraTakip.Services.Interfaces.Payments.IOperationalPolicyProvider>().RefreshAsync();
        var service = _scope.ServiceProvider.GetRequiredService<IChargeGenerationService>();
        await service.GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));

        var amount = await _ctx.Charges
            .Where(c => c.LeaseId == lease.Id)
            .SelectMany(c => c.LineItems)
            .Where(li => li.ChargeTypeId == fee.Id)
            .Select(li => li.Amount)
            .SingleAsync();
        Assert.Equal(6000m, amount);

        await service.RegenerateAsync(new RegenerateLeaseChargesInput(lease.Id, new DateTime(2026, 1, 1), string.Empty));
        Assert.True(await _ctx.Charges.AnyAsync(c => c.LeaseId == lease.Id && !c.IsDeleted));
    }

    private sealed record OnlineScenario(
        int TenantId, int ChargeId, int LineItemId, int OtherLineItemId, int OtherSpaceId, string ActorId);

    private OnlinePaymentService CreateOnlineService(IPermissionScopeReader scope, FakeOnlinePaymentProvider provider)
    {
        var unitOfWork = new UnitOfWork(_ctx);
        var chargeLineItemRepository = new ChargeLineItemRepository(_ctx);
        var chargeService = new ChargeService(
            new ChargeRepository(_ctx),
            new PaymentAllocationRepository(_ctx),
            new LeaseRepository(_ctx, TestBusinessClock.Create()),
            chargeLineItemRepository,
            scope,
            unitOfWork, TestBusinessClock.Create());
        return new OnlinePaymentService(
            chargeService,
            chargeLineItemRepository,
            new OnlinePaymentBusinessRules(),
            new OnlinePaymentTransactionRepository(_ctx),
            new OnlinePaymentEventRepository(_ctx),
            new PaymentAllocationRepository(_ctx),
            new PaymentStoreResolver(new PaymentStoreRoutingRepository(_ctx)),
            new StoreAccountRepository(_ctx),
            _protector,
            new TenantRepository(_ctx, TestBusinessClock.Create()),
            [provider],
            unitOfWork, TestBusinessClock.Create(), new TestOperationalPolicyProvider());
    }

    private async Task<OnlineScenario> SeedOnlineScenarioAsync()
    {
        var tenant = await AddTenantAsync("O");
        var otherTenant = await AddTenantAsync("P");
        var chargeType = new ChargeType
        {
            Name = $"Callback Borç Tipi {_suffix}",
            Code = $"CBCT_{_suffix}",
            IsActive = true,
            Behavior = ChargeTypeBehavior.UserManual
        };
        var store = new Store { Name = $"Callback Mağaza {_suffix}", Code = $"CBSTORE_{_suffix}", IsActive = true };
        store.Accounts.Add(new StoreAccount
        {
            ProviderCode = PaymentProviderCodes.Paratika,
            Currency = CurrencyCodes.Try,
            MerchantId = $"MERCHANT-{_suffix}",
            MerchantUser = "test-user",
            ProtectedMerchantPassword = _protector.Protect("test-password"),
            ValidFrom = DateTime.UtcNow,
            IsActive = true
        });
        _ctx.AddRange(chargeType, store);
        await _ctx.SaveChangesAsync();

        var space = await SpaceTestSeed.AddRootAsync(_ctx, $"Callback Alanı {_suffix}", 40m);
        var otherSpace = await SpaceTestSeed.AddRootAsync(_ctx, $"Callback Diğer Alan {_suffix}", 40m);
        var charge = NewCharge(tenant.Id, space.Id);
        var otherCharge = NewCharge(otherTenant.Id, otherSpace.Id);
        _ctx.Charges.AddRange(charge, otherCharge);
        await _ctx.SaveChangesAsync();
        var lineItem = NewLineItem(charge.Id, chargeType.Id);
        var otherLineItem = NewLineItem(otherCharge.Id, chargeType.Id);
        _ctx.ChargeLineItems.AddRange(lineItem, otherLineItem);
        _ctx.PaymentStoreRoutings.Add(new PaymentStoreRouting
        {
            ChargeTypeId = chargeType.Id,
            SpaceId = null,
            StoreId = store.Id,
            IsActive = true
        });
        await _ctx.SaveChangesAsync();
        var actorId = await _ctx.Users.Select(u => u.Id).FirstAsync();
        return new OnlineScenario(tenant.Id, charge.Id, lineItem.Id, otherLineItem.Id, otherSpace.Id, actorId);
    }

    private static Charge NewCharge(int tenantId, int spaceId) => new()
    {
        ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
        TenantId = tenantId,
        SpaceId = spaceId,
        PeriodStart = new DateTime(2026, 1, 1),
        PeriodEnd = new DateTime(2026, 1, 31),
        DueDate = new DateTime(2026, 2, 5),
        ExpectedAmount = 1000m,
        TotalAmount = 1000m,
        PaidAmount = 0m,
        Status = ChargeStatus.Pending
    };

    private static ChargeLineItem NewLineItem(int chargeId, int chargeTypeId) => new()
    {
        ChargeId = chargeId,
        ChargeTypeId = chargeTypeId,
        Description = "Callback kalemi",
        Amount = 1000m,
        TotalAmount = 1000m
    };

    private static FakeOnlinePaymentProvider ApprovedProvider() => new(queryResult: new PaymentInquiryResult(
        IsSuccessful: true,
        ProviderTransactionId: "PGTRAN-CALLBACK",
        ResponseCode: "00",
        TransactionStatus: "AP",
        ErrorCode: null,
        SafeMessage: "Approved"));

    public static TheoryData<string> CallbackReaders => new() { "uninitialized", "narrowed" };

    [Theory]
    [MemberData(nameof(CallbackReaders))]
    public async Task OnlinePaymentComplete_ScopeShrinksAfterInitiate_CompletesOnlyTheInitiatedPayment(string readerKind)
    {
        var scenario = await SeedOnlineScenarioAsync();
        var initiated = await CreateOnlineService(TestScopes.Global(), new FakeOnlinePaymentProvider()).InitiateAsync(
            new InitiateOnlinePaymentInput(
                scenario.TenantId, scenario.ChargeId, scenario.LineItemId, 600m, scenario.ActorId));
        var otherSpacePath = (await _ctx.Spaces.SingleAsync(s => s.Id == scenario.OtherSpaceId)).Path;
        IPermissionScopeReader callbackReader = readerKind == "uninitialized"
            ? TestScopes.Uninitialized()
            : TestScopes.For(otherSpacePath);

        var result = await CreateOnlineService(callbackReader, ApprovedProvider()).CompleteAsync(
            new CompleteOnlinePaymentInput(initiated.MerchantPaymentId, scenario.TenantId));

        Assert.Equal(OnlinePaymentTransactionStatus.Approved, result.Status);
        Assert.Equal(scenario.ChargeId, result.ChargeId);
        var payment = await _ctx.PaymentAllocations.SingleAsync(p => p.Id == result.PaymentAllocationId);
        Assert.Equal(scenario.ChargeId, payment.ChargeId);
        Assert.Equal(scenario.LineItemId, payment.ChargeLineItemId);
        Assert.Equal(PaymentStatus.Approved, payment.Status);
        Assert.Equal(600m, (await _ctx.ChargeLineItems.SingleAsync(li => li.Id == scenario.LineItemId)).PaidAmount);

        Assert.Equal(0m, (await _ctx.ChargeLineItems.SingleAsync(li => li.Id == scenario.OtherLineItemId)).PaidAmount);
        Assert.False(await _ctx.PaymentAllocations.AnyAsync(p => p.ChargeLineItemId == scenario.OtherLineItemId));
        Assert.Single(await _ctx.PaymentAllocations
            .Where(p => p.ChargeLineItemId == scenario.LineItemId).ToListAsync());
    }
}
