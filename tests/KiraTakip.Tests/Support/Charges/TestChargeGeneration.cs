using KiraTakip.Data;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Pricing;

namespace KiraTakip.Tests;

internal static class TestChargeGeneration
{
    public static ChargeGenerationService Create(
        ApplicationDbContext context,
        IOperationalPolicyProvider? policy = null,
        IPermissionScopeReader? scope = null)
    {
        var clock = TestBusinessClock.Create();
        var leaseRepository = new LeaseRepository(context, clock);
        var rateRepository = new LeaseRateRepository(context);
        var spaceRepository = new SpaceRepository(context, clock);
        var tenantRepository = new TenantRepository(context, clock);
        var rateResolver = new RateResolverService(
            rateRepository,
            new SpaceRateResolver(
                spaceRepository,
                new SpaceRateRepository(context),
                new RateScheduleRepository(context)),
            leaseRepository,
            tenantRepository);
        return new ChargeGenerationService(
            new ChargeRepository(context),
            new ChargeTypeRepository(context),
            new UnitOfWork(context),
            rateResolver,
            leaseRepository,
            rateRepository,
            spaceRepository,
            tenantRepository,
            scope ?? TestScopes.Global(),
            clock,
            new ChargeLineItemRepository(context),
            policy ?? new TestOperationalPolicyProvider());
    }
}
