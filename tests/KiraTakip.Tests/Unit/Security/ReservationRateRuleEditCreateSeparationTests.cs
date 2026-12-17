using System.Reflection;
using KiraTakip.Authorization;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class ReservationRateRuleEditCreateSeparationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task EditPost_WithNonPositiveId_ReturnsNotFoundWithoutCallingService(int id)
    {
        var controller = new AdminReservationRateRuleController(null!, null!);
        var vm = new ReservationRateOverrideViewModel { SpaceId = 1, ChargeTypeId = 1 };

        var result = await controller.Edit(id, vm);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task EditPost_WithZeroId_DoesNotLetViewModelIdCreateRule()
    {
        var controller = new AdminReservationRateRuleController(null!, null!);
        var vm = new ReservationRateOverrideViewModel { Id = 5, SpaceId = 1, ChargeTypeId = 1 };

        var result = await controller.Edit(0, vm);

        Assert.IsType<NotFoundResult>(result);
        Assert.Equal(5, vm.Id);
    }

    [Fact]
    public void CreateAndEditPost_AreProtectedByTheirOwnPermissions()
    {
        var controllerType = typeof(AdminReservationRateRuleController);
        var posts = controllerType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<HttpPostAttribute>() != null)
            .ToDictionary(
                m => m.GetCustomAttribute<HttpPostAttribute>()!.Template!,
                m => m.GetCustomAttribute<AuthorizeAttribute>()?.Policy);

        Assert.Equal(PermissionCatalog.ReservationRateRule.Create, posts["Create"]);
        Assert.Equal(PermissionCatalog.ReservationRateRule.Edit, posts["Edit/{id}"]);
        Assert.NotEqual(posts["Create"], posts["Edit/{id}"]);
    }
}
