using System.Reflection;
using KiraTakip.Authorization;
using KiraTakip.Models.Dtos;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Tests.Integration.SecurityAccess;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class LeaseDefaultLineItemsPermissionTests
{
    private static LeaseController Controller(params string[] granted)
        => new(
            EmptyLeaseService.Create(), null!, null!, null!, null!, null!, null!, null!, null!, null!,
            new AccessPermissionService(granted), null!, TestBusinessClock.Create());

    private static GetDefaultLeaseLineItemsViewModel Query()
        => new() { SpaceId = 1, TenantId = 2, StartDate = new DateTime(2026, 1, 1) };

    [Fact]
    public async Task GetDefaultLineItems_WithoutAnyLeaseWritePermission_IsForbidden()
    {
        var result = await Controller(PermissionCatalog.Lease.Module, PermissionCatalog.Lease.Terminate)
            .GetDefaultLineItems(Query());

        Assert.IsType<ForbidResult>(result);
    }

    [Theory]
    [InlineData(nameof(PermissionCatalog.Lease.Create))]
    [InlineData(nameof(PermissionCatalog.Lease.UpdateDraft))]
    [InlineData(nameof(PermissionCatalog.Lease.ResubmitRevision))]
    [InlineData(nameof(PermissionCatalog.Lease.CreateGroup))]
    [InlineData(nameof(PermissionCatalog.Lease.UpdateGroup))]
    [InlineData(nameof(PermissionCatalog.Lease.ResubmitGroup))]
    [InlineData(nameof(PermissionCatalog.Lease.RestructureGroup))]
    public async Task GetDefaultLineItems_WithAnyOfTheSevenScreenPermissions_Passes(string permissionName)
    {
        var permission = (string)typeof(PermissionCatalog.Lease)
            .GetField(permissionName, BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;

        var result = await Controller(permission).GetDefaultLineItems(Query());

        Assert.IsType<JsonResult>(result);
    }

    public class EmptyLeaseService : DispatchProxy
    {
        public static ILeaseService Create() => Create<ILeaseService, EmptyLeaseService>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Assert.Equal(nameof(ILeaseService.GetDefaultLineItemsAsync), targetMethod!.Name);
            return Task.FromResult<IList<ChargeLineItemPreview>>([]);
        }
    }
}
