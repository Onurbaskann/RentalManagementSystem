using KiraTakip.Data;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Settings;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Identity;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Leases;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Pricing;
using KiraTakip.Services.Reporting;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

internal sealed class LeaseServiceTestHarness(ApplicationDbContext context, PermissionScopeContext? scopeContext = null)
{
    private readonly PermissionScopeContext _scopeContext = scopeContext ?? TestScopes.Global();

    public OperationalPolicySettings? FreezePolicy { get; set; }

    public bool AnchoredMonthly { get; set; }

    private TestOperationalPolicyProvider Policy()
        => new(new OperationalPolicySettings { AnchoredMonthlyPeriods = AnchoredMonthly });

    public sealed record Seed(
        string Suffix,
        int SpaceId,
        int TenantId,
        string ApplicantId,
        string ReviewerId,
        int RentChargeTypeId);

    public static SpaceAccessScope Scope() => new(true, []);

    public IPermissionScopeReader ScopeReader => _scopeContext;

    public IReadOnlyCollection<LeaseRateOverrideInput> Rates(Seed seed)
        => [new LeaseRateOverrideInput(seed.RentChargeTypeId, 1000, CalculationMethod.Fixed, 20)];

    public async Task<Seed> SeedAsync(decimal area = 50)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"SNP-{suffix}", Name = $"Anlık Kiracı {suffix}" };
        var applicant = CreateUser($"snp-app-{suffix}", $"Başvuran {suffix}");
        var reviewer = CreateUser($"snp-rev-{suffix}", $"Onaylayan {suffix}");
        context.AddRange(tenant, applicant, reviewer);
        await context.SaveChangesAsync();
        var rentChargeType = await context.ChargeTypes.SingleAsync(type =>
            type.Code == BorcTipiConsts.Kira);
        rentChargeType.IsActive = true;
        var space = await SpaceTestSeed.AddRootAsync(context, $"Anlık Alan {suffix}", area);
        return new Seed(
            suffix,
            space.Id,
            tenant.Id,
            applicant.Id,
            reviewer.Id,
            rentChargeType.Id);
    }

    public Task<Space> AddSpaceAsync(Seed seed, decimal area)
        => SpaceTestSeed.AddRootAsync(context, $"Anlık Alan 2 {seed.Suffix}", area);

    public async Task<int> AddTenantAsync(string suffix)
    {
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"SNP2-{suffix}", Name = $"Anlık Kiracı 2 {suffix}" };
        context.Tenants.Add(tenant);
        await context.SaveChangesAsync();
        return tenant.Id;
    }

    public async Task<Lease> CreateDraftAsync(
        Seed seed,
        DateTime startDate,
        DateTime endDate,
        int? spaceId = null,
        int? tenantId = null)
    {
        var lease = await LoadLeaseAsync(await CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [spaceId ?? seed.SpaceId],
            tenantId ?? seed.TenantId,
            startDate,
            endDate,
            9,
            "Test başvurusu",
            Rates(seed))));
        lease.CreatedBy = seed.ApplicantId;
        await context.SaveChangesAsync();
        await context.Entry(lease).ReloadAsync();
        return lease;
    }

    public async Task<Lease> LoadLeaseAsync(int leaseId)
        => (await context.Leases.FindAsync(leaseId))!;

    public async Task<Lease> CreateActiveLeaseWithChargesAsync(
        Seed seed, DateTime start, DateTime end, int graceDays, BillingPeriod period, decimal rent)
    {
        var lease = await LoadLeaseAsync(await CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [seed.SpaceId], seed.TenantId, start, end, graceDays, "Test başvurusu",
            [new LeaseRateOverrideInput(seed.RentChargeTypeId, rent, CalculationMethod.Fixed, 20)])));
        lease.Status = LeaseStatus.Active;
        lease.BillingPeriod = period;
        await context.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(context, lease.Id, anchoredMonthly: AnchoredMonthly);
        await TestChargeGeneration.Create(context, Policy(), _scopeContext)
            .GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        context.ChangeTracker.Clear();
        return lease;
    }

    public async Task<List<Charge>> CurrentChargesAsync(int leaseId, ChargeSourceType source = ChargeSourceType.Lease)
    {
        context.ChangeTracker.Clear();
        return await context.Charges.AsNoTracking()
            .Include(charge => charge.LineItems)
            .Where(charge => charge.LeaseId == leaseId && charge.SourceType == source && !charge.IsReplacedByRegeneration)
            .OrderBy(charge => charge.PeriodStart)
            .ToListAsync();
    }

    public async Task AddAllRequiredDocumentsAsync(int leaseId)
    {
        var requiredTypes = await context.DocumentTypes
            .Where(type => type.TargetEntity == DocumentOwnerType.Lease
                && type.Required
                && type.IsActive)
            .ToListAsync();
        context.Belgeler.AddRange(requiredTypes.Select(type => new Document
        {
            DocumentTypeId = type.Id,
            OwnerType = DocumentOwnerType.Lease,
            OwnerId = leaseId,
            FileName = $"required-{type.Id}.pdf",
            MimeType = "application/pdf",
            FileSize = 1
        }));
        await context.SaveChangesAsync();
    }

    public LeaseService CreateService(string actorUserId, params string[] actorPermissions)
    {
        var leaseRepository = new LeaseRepository(context, TestBusinessClock.Create());
        var rateRepository = new LeaseRateRepository(context);
        var chargeTypeRepository = new ChargeTypeRepository(context);
        var rateResolver = new RateResolverService(
            rateRepository,
            new SpaceRateResolver(
                new SpaceRepository(context, TestBusinessClock.Create()),
                new SpaceRateRepository(context),
                new RateScheduleRepository(context)),
            leaseRepository,
            new TenantRepository(context, TestBusinessClock.Create()));
        var batchRateResolver = new BatchRateResolver(
            rateRepository,
            new SpaceRepository(context, TestBusinessClock.Create()),
            new SpaceRateRepository(context),
            new RateScheduleRepository(context),
            leaseRepository);
        var chargeGeneration = TestChargeGeneration.Create(context, Policy(), _scopeContext);
        return new LeaseService(
            leaseRepository,
            rateRepository,
            new ChargeLineItemRepository(context),
            chargeTypeRepository,
            new TenantRepository(context, TestBusinessClock.Create()),
            chargeGeneration,
            new UnitOfWork(context),
            new StatisticsService(
                chargeTypeRepository,
                leaseRepository,
                rateRepository,
                rateResolver,
                batchRateResolver,
                Policy(), TestBusinessClock.Create()),
            new LeaseReviewHistoryRepository(context),
            new DocumentRepository(context),
            new DocumentTypeRepository(context),
            new ApplicationUserRepository(context),
            new TestUserContext(actorUserId),
            CreateRules(leaseRepository, rateRepository, chargeTypeRepository, chargeGeneration),
            CreateDocumentService(actorUserId),
            _scopeContext,
            TestBusinessClock.Create(),
            new PreAllocationRepository(context, TestBusinessClock.Create()),
            Policy(),
            new TestLeaseApproverPolicy(actorPermissions),
            new TestCurrentUserPermissions(actorPermissions));
    }

    private DocumentService CreateDocumentService(string actorUserId)
        => new(
            new DocumentRepository(context),
            new DocumentContentRepository(context),
            new DocumentTypeRepository(context),
            new TenantRepository(context, TestBusinessClock.Create()),
            new LeaseRepository(context, TestBusinessClock.Create()),
            new PaymentAllocationRepository(context),
            new TestDocumentAccessPolicy(),
            _scopeContext,
            new TestUserContext(actorUserId),
            new UnitOfWork(context), TestBusinessClock.Create());

    private LeaseApplicationRules CreateRules(
        LeaseRepository leaseRepository,
        LeaseRateRepository rateRepository,
        ChargeTypeRepository chargeTypeRepository,
        ChargeGenerationService chargeGeneration)
        => new(
            leaseRepository,
            rateRepository,
            chargeTypeRepository,
            new TenantRepository(context, TestBusinessClock.Create()),
            chargeGeneration,
            new DocumentRepository(context),
            new DocumentTypeRepository(context),
            new LeaseReviewHistoryRepository(context),
            _scopeContext,
            new SpaceLockRepository(context),
            new PreAllocationRepository(context, TestBusinessClock.Create()),
            TestBusinessClock.Create(),
            CreateFreezeService(leaseRepository, rateRepository, chargeTypeRepository), Policy());

    public LeaseApplicationRules CreateApplicationRules()
        => CreateRules(
            new LeaseRepository(context, TestBusinessClock.Create()),
            new LeaseRateRepository(context),
            new ChargeTypeRepository(context),
            null!);

    public LeaseRateFreezeService CreateFreezeService()
        => CreateFreezeService(
            new LeaseRepository(context, TestBusinessClock.Create()),
            new LeaseRateRepository(context),
            new ChargeTypeRepository(context));

    public SpaceRateResolver CreateSpaceRateResolver()
        => new(
            new SpaceRepository(context, TestBusinessClock.Create()),
            new SpaceRateRepository(context),
            new RateScheduleRepository(context));

    private LeaseRateFreezeService CreateFreezeService(
        LeaseRepository leaseRepository,
        LeaseRateRepository rateRepository,
        ChargeTypeRepository chargeTypeRepository)
        => new(
            leaseRepository,
            rateRepository,
            chargeTypeRepository,
            new TenantRepository(context, TestBusinessClock.Create()),
            CreateSpaceRateResolver(),
            new PaymentStoreRoutingRepository(context),
            TestBusinessClock.Create(), new TestOperationalPolicyProvider(new OperationalPolicySettings
            {
                OnlinePaymentEnabled = FreezePolicy?.OnlinePaymentEnabled ?? true,
                AnchoredMonthlyPeriods = AnchoredMonthly
            }));

    public LeaseGroupService CreateGroupService(
        string actorUserId,
        IDepositRefundStatusService? depositRefundStatusService = null,
        params string[] actorPermissions)
    {
        var leaseRepository = new LeaseRepository(context, TestBusinessClock.Create());
        var rateRepository = new LeaseRateRepository(context);
        var chargeTypeRepository = new ChargeTypeRepository(context);
        var rateResolver = new RateResolverService(
            rateRepository,
            new SpaceRateResolver(
                new SpaceRepository(context, TestBusinessClock.Create()),
                new SpaceRateRepository(context),
                new RateScheduleRepository(context)),
            leaseRepository,
            new TenantRepository(context, TestBusinessClock.Create()));
        var chargeGeneration = TestChargeGeneration.Create(context, Policy(), _scopeContext);
        var batchRateResolver = new BatchRateResolver(
            rateRepository,
            new SpaceRepository(context, TestBusinessClock.Create()),
            new SpaceRateRepository(context),
            new RateScheduleRepository(context),
            leaseRepository);
        return new LeaseGroupService(
            new LeaseGroupRepository(context),
            leaseRepository,
            rateRepository,
            new DocumentRepository(context),
            new ApplicationUserRepository(context),
            chargeGeneration,
            CreateRules(leaseRepository, rateRepository, chargeTypeRepository, chargeGeneration),
            new StatisticsService(
                chargeTypeRepository,
                leaseRepository,
                rateRepository,
                rateResolver,
                batchRateResolver,
                Policy(), TestBusinessClock.Create()),
            depositRefundStatusService ?? new DummyDepositRefundStatusService(),
            new TestUserContext(actorUserId),
            _scopeContext,
            new UnitOfWork(context),
            TestBusinessClock.Create(),
            new TestLeaseApproverPolicy(actorPermissions),
            new TestCurrentUserPermissions(actorPermissions),
            Policy());
    }

    private static ApplicationUser CreateUser(string userName, string displayName) => new()
    {
        Id = Guid.NewGuid().ToString(),
        UserName = userName,
        NormalizedUserName = userName.ToUpperInvariant(),
        AdSoyad = displayName,
        UserType = UserType.Internal
    };

    private sealed class TestDocumentAccessPolicy : IDocumentAccessPolicy
    {
        public Task<DocumentAccessContext> GetAsync(
            DocumentOperation operation,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new DocumentAccessContext(
                [DocumentOwnerType.Tenant, DocumentOwnerType.Payment, DocumentOwnerType.Lease]));
    }

    private sealed class TestUserContext(string userId) : ICurrentUserContext
    {
        public string? UserId => userId;
        public UserType? UserType => KiraTakip.Models.Enums.UserType.Internal;
        public int? TenantId => null;
        public bool IsKiraciUser => false;
        public bool IsSuperAdmin => false;
    }
}
