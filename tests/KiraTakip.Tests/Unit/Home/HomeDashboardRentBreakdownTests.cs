using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Home;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Home;
using KiraTakip.Services.Interfaces.Banking;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Tests.Integration.Home;

namespace KiraTakip.Tests;

public class HomeDashboardRentBreakdownTests
{
    private static LeaseListItemDto ActiveLease(int id, decimal amount, BillingPeriod period) => new()
    {
        Id = id,
        TenantId = id,
        Status = LeaseStatus.Active,
        StartDate = new DateTime(2026, 1, 1),
        EndDate = new DateTime(2027, 12, 31),
        AsOf = new DateTime(2026, 12, 2),
        MonthlyAmount = amount,
        BillingPeriod = period
    };

    private static Task<HomeDashboardDto> GetAsync(List<LeaseListItemDto> leases)
    {
        var service = new HomeDashboardService(
            StubProxy.Create<ISpaceService>(_ => Task.FromResult(new List<SpaceOccupancyNodeDto>())),
            StubProxy.Create<ILeaseService>(_ => Task.FromResult(leases)),
            StubProxy.Create<IChargeService>(_ => throw new NotSupportedException()),
            StubProxy.Create<IPaymentService>(_ => throw new NotSupportedException()),
            StubProxy.Create<IBankTransactionService>(_ => Task.FromResult(0)),
            StubProxy.Create<IReservationService>(_ => Task.FromResult(new List<ReservationListItemDto>())),
            new TestOperationalPolicyProvider(),
            TestBusinessClock.At(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)),
            StubProxy.Create<ILeaseTufeIncreaseService>(_ => Task.FromResult(0)));
        return service.GetDashboardAsync(new GetHomeDashboardInput(IncludePayment: false));
    }

    [Fact]
    public async Task MixedPeriods_ShowSeparateTotalsAndWeightedAnnualEstimate()
    {
        var dashboard = await GetAsync(
        [
            ActiveLease(1, 10_000m, BillingPeriod.Monthly),
            ActiveLease(2, 30_000m, BillingPeriod.Quarterly),
            ActiveLease(3, 120_000m, BillingPeriod.Yearly)
        ]);

        Assert.Equal(10_000m, dashboard.TotalMonthlyRevenue);
        Assert.Equal(30_000m, dashboard.QuarterlyRentTotal);
        Assert.Equal(120_000m, dashboard.YearlyRentTotal);
        Assert.Equal(10_000m * 12 + 30_000m * 4 + 120_000m, dashboard.ProjectedAnnualRevenue);
    }

    [Fact]
    public async Task OnlyMonthlyLeases_KeepMonthlyCardUnchanged()
    {
        var dashboard = await GetAsync(
        [
            ActiveLease(1, 10_000m, BillingPeriod.Monthly),
            ActiveLease(2, 5_000m, BillingPeriod.Monthly)
        ]);

        Assert.Equal(15_000m, dashboard.TotalMonthlyRevenue);
        Assert.Equal(0m, dashboard.QuarterlyRentTotal);
        Assert.Equal(0m, dashboard.YearlyRentTotal);
        Assert.Equal(180_000m, dashboard.ProjectedAnnualRevenue);
    }
}
