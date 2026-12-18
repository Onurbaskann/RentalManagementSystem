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

public class HomeDashboardPaymentTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task GetDashboardAsync_ReadsPaymentsOnlyWhenIncluded(bool includePayment, int expectedReads)
    {
        var reads = 0;
        var payments = StubProxy.Create<IPaymentService>(method =>
        {
            Assert.Equal(nameof(IPaymentService.GetAllAsync), method.Name);
            reads++;
            return Task.FromResult(new List<PaymentListItemDto>
            {
                new() { Status = PaymentStatus.PendingApproval }
            });
        });
        var charges = StubProxy.Create<IChargeService>(method => method.Name switch
        {
            nameof(IChargeService.UpdateDelaysAsync) => Task.CompletedTask,
            nameof(IChargeService.GetListAsync) => Task.FromResult(new List<ChargeListItemDto>()),
            _ => throw new NotSupportedException()
        });
        var dashboardService = new HomeDashboardService(
            StubProxy.Create<ISpaceService>(_ => Task.FromResult(new List<SpaceOccupancyNodeDto>())),
            StubProxy.Create<ILeaseService>(_ => Task.FromResult(new List<LeaseListItemDto>())),
            charges,
            payments,
            StubProxy.Create<IBankTransactionService>(_ => Task.FromResult(0)),
            StubProxy.Create<IReservationService>(_ => Task.FromResult(new List<ReservationListItemDto>())),
            new TestOperationalPolicyProvider(),
            TestBusinessClock.At(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)),
            StubProxy.Create<ILeaseTufeIncreaseService>(_ => Task.FromResult(0)));

        var dashboard = await dashboardService.GetDashboardAsync(new GetHomeDashboardInput(includePayment));

        Assert.Equal(includePayment, dashboard.HasPaymentAccess);
        Assert.Equal(expectedReads, reads);
        Assert.Equal(expectedReads, dashboard.PendingPaymentApprovalCount);
    }
}
