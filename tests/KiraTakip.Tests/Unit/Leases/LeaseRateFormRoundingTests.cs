using System.Reflection;
using KiraTakip.Authorization;
using KiraTakip.Domain.Pricing;
using KiraTakip.Models.Dtos;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Tests.Integration.SecurityAccess;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class LeaseRateFormRoundingTests
{
    public class FourDecimalLeaseService : DispatchProxy
    {
        public static ILeaseService Create() => Create<ILeaseService, FourDecimalLeaseService>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => Task.FromResult<IList<ChargeLineItemPreview>>(
                [new ChargeLineItemPreview { ChargeTypeId = 1, UnitValue = 12.3456m, IsRateFound = true }]);
    }

    [Fact]
    public async Task GetDefaultLineItems_RoundsFourDecimalRateToTwo_AndAcceptedByRateRule()
    {
        var controller = new LeaseController(
            FourDecimalLeaseService.Create(), null!, null!, null!, null!, null!, null!, null!, null!, null!,
            new AccessPermissionService([PermissionCatalog.Lease.Create]), null!, TestBusinessClock.Create());

        var result = await controller.GetDefaultLineItems(
            new GetDefaultLeaseLineItemsViewModel { SpaceId = 1, TenantId = 2, StartDate = new DateTime(2026, 1, 1) });

        var item = Assert.Single(Assert.IsAssignableFrom<IEnumerable<LeaseLineItemInputDto>>(
            Assert.IsType<JsonResult>(result).Value));
        Assert.Equal(12.35m, item.UnitValue);
        Assert.Equal(12.35m, item.DefaultUnitValue);
        Assert.False(item.IsUserModified);
        Assert.True(RateValueInputRules.IsValidUnitValue(item.UnitValue));
    }

    [Fact]
    public void SavedFourDecimalOverride_FormModelHasTwoDecimals_AndSavesUnchanged()
    {
        var method = typeof(LeaseController).GetMethod(
            "ToLeaseLineItemInput", BindingFlags.NonPublic | BindingFlags.Static)!;

        var item = (LeaseLineItemInputDto)method.Invoke(null, [new LeaseRateDto { ChargeTypeId = 1, UnitValue = 12.3456m }])!;

        Assert.Equal(12.35m, item.UnitValue);
        Assert.Equal(item.UnitValue, item.DefaultUnitValue);
        Assert.True(RateValueInputRules.IsValidUnitValue(item.UnitValue));
    }
}
