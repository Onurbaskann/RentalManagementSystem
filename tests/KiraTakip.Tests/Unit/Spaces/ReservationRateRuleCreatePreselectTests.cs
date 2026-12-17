using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests.Unit.Spaces;

public class ReservationRateRuleCreatePreselectTests
{
    [Theory]
    [InlineData(42)]
    [InlineData(null)]
    public async Task CreateGet_PreselectsSpaceOnlyWhenGiven(int? spaceId)
    {
        var controller = new AdminReservationRateRuleController(
            SpaceControllerTabRedirectTests.StubService<IReservationService>.Create(),
            SpaceControllerTabRedirectTests.StubService<KiraTakip.Services.Interfaces.Pricing.IReferenceRateService>.Create());

        var view = Assert.IsType<ViewResult>(await controller.Create(spaceId));

        Assert.Equal(spaceId, Assert.IsType<ReservationRateOverrideViewModel>(view.Model).SpaceId);
    }
}
