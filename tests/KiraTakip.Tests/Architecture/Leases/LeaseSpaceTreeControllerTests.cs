using System.Reflection;
using System.Text.Json;
using KiraTakip.Authorization;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class LeaseSpaceTreeControllerTests
{
    [Theory]
    [InlineData(nameof(LeaseController.SpaceTree))]
    [InlineData(nameof(LeaseController.PreAllocationPreview))]
    public void TreeEndpoints_AreGetJsonAndProtectedByLeaseModulePolicy(string actionName)
    {
        var method = Assert.Single(
            typeof(LeaseController).GetMethods(BindingFlags.Instance | BindingFlags.Public),
            item => item.Name == actionName);

        Assert.NotNull(method.GetCustomAttribute<HttpGetAttribute>());
        Assert.Null(method.GetCustomAttribute<HttpPostAttribute>());
        Assert.Equal(
            PermissionCatalog.Lease.Module,
            Assert.Single(method.GetCustomAttributes<AuthorizeAttribute>()).Policy);
        Assert.Equal(typeof(Task<IActionResult>), method.ReturnType);
    }

    [Fact]
    public void TreeEndpoints_DoNotChangeState_SoNoWritePermissionIsRequired()
    {
        var nonGet = new[] { nameof(LeaseController.SpaceTree), nameof(LeaseController.PreAllocationPreview) }
            .Select(name => typeof(LeaseController).GetMethod(name)!)
            .Where(method => method.GetCustomAttribute<HttpGetAttribute>() == null);

        Assert.Empty(nonGet);
    }

    [Fact]
    public async Task SpaceTree_ShouldReturnFlatNodeJsonFromServiceWithoutReadingScopeItself()
    {
        var service = StubLeaseService.Create(
            new LeaseSpaceTreeNodeDto(1, null, "Bina", "Bina", 100m, false, 0, LeaseSpaceNodeState.Occupied),
            new LeaseSpaceTreeNodeDto(2, 1, "Ofis", "Bina / Ofis", 40m, false, 1, LeaseSpaceNodeState.OwnPreAllocation));
        var controller = new LeaseController(service, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, TestBusinessClock.Create());

        var result = await controller.SpaceTree(new GetLeaseSpaceTreeViewModel
        {
            RootId = 1,
            StartDate = new DateTime(2030, 1, 1),
            EndDate = new DateTime(2030, 12, 31),
            TenantId = 5
        });

        var json = JsonSerializer.Serialize(Assert.IsType<JsonResult>(result).Value);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("rootId").GetInt32());
        var nodes = root.GetProperty("nodes").EnumerateArray().ToList();
        Assert.Equal(2, nodes.Count);
        Assert.Equal("Occupied", nodes[0].GetProperty("state").GetString());
        Assert.False(nodes[0].GetProperty("selectable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, nodes[0].GetProperty("parentId").ValueKind);
        Assert.Equal("OwnPreAllocation", nodes[1].GetProperty("state").GetString());
        Assert.True(nodes[1].GetProperty("selectable").GetBoolean());
        Assert.Equal(1, nodes[1].GetProperty("depth").GetInt32());
        Assert.Equal("Bina / Ofis", nodes[1].GetProperty("namePath").GetString());
        foreach (var name in new[] { "id", "parentId", "name", "namePath", "area", "isShared", "depth", "state", "selectable" })
            Assert.True(nodes[0].TryGetProperty(name, out _), name);
    }

    [Fact]
    public void LeaseController_DoesNotReadScopeItself()
    {
        var constructor = Assert.Single(typeof(LeaseController).GetConstructors());

        Assert.DoesNotContain(constructor.GetParameters(), parameter =>
            parameter.ParameterType.Name.Contains("ScopeReader", StringComparison.Ordinal)
            || parameter.ParameterType.Name.Contains("ScopeContext", StringComparison.Ordinal));
    }

    public class StubLeaseService : DispatchProxy
    {
        private IReadOnlyList<LeaseSpaceTreeNodeDto> _nodes = [];

        public static ILeaseService Create(params LeaseSpaceTreeNodeDto[] nodes)
        {
            var proxy = Create<ILeaseService, StubLeaseService>();
            ((StubLeaseService)(object)proxy)._nodes = nodes;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Assert.Equal(nameof(ILeaseService.GetSpaceTreeAsync), targetMethod!.Name);
            var input = Assert.IsType<GetLeaseSpaceTreeInput>(Assert.Single(args!));
            Assert.Equal(5, input.TenantId);
            return Task.FromResult(_nodes);
        }
    }
}
