using System.Reflection;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Hashids;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Tenants;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Filters;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;

namespace KiraTakip.Tests.Unit.Spaces;

public class SpaceControllerTabRedirectTests
{
    private const int RootId = 7;
    private const int NodeId = 9;

    public class StubService<T> : DispatchProxy where T : class
    {
        private string? _throwOn;
        private Exception? _exception;

        public static T Create(string? throwOn = null, Exception? exception = null)
        {
            var proxy = Create<T, StubService<T>>();
            var stub = (StubService<T>)(object)proxy;
            stub._throwOn = throwOn;
            stub._exception = exception;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == _throwOn)
                throw _exception!;

            var returnType = targetMethod.ReturnType;
            if (returnType == typeof(Task))
                return Task.CompletedTask;

            var resultType = returnType.GetGenericArguments()[0];
            object? value = resultType == typeof(SpaceSaveResult)
                ? new SpaceSaveResult(NodeId, [])
                : resultType.GetConstructor(Type.EmptyTypes) != null ? Activator.CreateInstance(resultType) : null;
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(resultType).Invoke(null, [value]);
        }
    }

    private sealed class MemoryTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }

    private static SpaceController CreateController(string? throwOn = null, Exception? exception = null)
    {
        var httpContext = new DefaultHttpContext();
        return new SpaceController(
            StubService<ISpaceService>.Create(throwOn, exception),
            StubService<ISpaceTypeService>.Create(),
            StubService<ISpaceAttributeService>.Create(),
            StubService<ISpaceRateService>.Create(),
            StubService<ITenantCategoryService>.Create(),
            StubService<IChargeTypeService>.Create())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new MemoryTempDataProvider())
        };
    }

    private static void AssertRedirect(IActionResult result, int rootId, int nodeId, string tab)
    {
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(SpaceController.Tree), redirect.ActionName);
        Assert.Equal(rootId.ToHashId(), redirect.RouteValues!["id"]);
        Assert.Equal(nodeId.ToHashId(), redirect.RouteValues["node"]);
        Assert.Equal(tab, redirect.RouteValues["tab"]);
    }

    [Fact]
    public async Task Edit_Success_ReturnsToGeneralTab()
        => AssertRedirect(
            await CreateController().Edit(NodeId, new SpaceFormViewModel { RootId = RootId }), RootId, NodeId, SpaceTabs.General);

    [Fact]
    public async Task CreateChild_Success_ReturnsToChildrenTabOfNewNode()
        => AssertRedirect(
            await CreateController().Create(new SpaceFormViewModel { RootId = RootId, ParentId = 3 }), RootId, NodeId, SpaceTabs.Children);

    [Fact]
    public async Task CreateRoot_Success_ReturnsToGeneralTabOfNewRoot()
        => AssertRedirect(
            await CreateController().Create(new SpaceFormViewModel()), NodeId, NodeId, SpaceTabs.General);

    [Fact]
    public async Task Deactivate_And_Activate_ReturnToGeneralTab()
    {
        AssertRedirect(await CreateController().Deactivate(NodeId, RootId), RootId, NodeId, SpaceTabs.General);
        AssertRedirect(await CreateController().Activate(NodeId, RootId), RootId, NodeId, SpaceTabs.General);
    }

    [Theory]
    [InlineData(SpaceRateOperations.Save)]
    [InlineData(SpaceRateOperations.Delete)]
    public async Task EditRate_Success_ReturnsToRatesTab(string operation)
        => AssertRedirect(
            await CreateController().EditRate(NodeId, new SpaceRateFormViewModel { RootId = RootId, Operation = operation }),
            RootId, NodeId, SpaceTabs.Rates);

    [Fact]
    public async Task EditAddress_Success_ReturnsToAddressTab()
        => AssertRedirect(
            await CreateController().EditAddress(NodeId, new SpaceAddressFormViewModel { RootId = RootId }), RootId, NodeId, SpaceTabs.Address);

    [Fact]
    public async Task EditAttributes_Success_ReturnsToAttributesTab()
        => AssertRedirect(
            await CreateController().EditAttributes(NodeId, new SpaceAttributesFormViewModel { RootId = RootId }), RootId, NodeId, SpaceTabs.Attributes);

    [Fact]
    public async Task CreateRoot_ValidationError_ReturnsIndexWithSameFormAndModelState()
    {
        var exception = new BusinessValidationException("Code", "Kod kullanılıyor.");
        var controller = CreateController(nameof(ISpaceService.CreateAsync), exception);
        var form = new SpaceFormViewModel { Code = "K1", Name = "Kök" };

        var result = await controller.Create(form);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(nameof(SpaceController.Index), view.ViewName);
        Assert.Same(form, Assert.IsType<SpaceIndexViewModel>(view.Model).Form);
        Assert.Contains("Kod kullanılıyor.", controller.ModelState["Code"]!.Errors.Select(e => e.ErrorMessage));
    }

    [Theory]
    [InlineData(SpaceTabs.Attributes)]
    [InlineData(SpaceTabs.Rates)]
    [InlineData(SpaceTabs.Children)]
    public void ChildFormValidationError_ReturnsToRefererWithSameTab(string tab)
    {
        var referer = $"https://localhost/Space/{RootId}?node={NodeId}&tab={tab}";
        var http = new DefaultHttpContext();
        http.Request.Headers.Accept = "text/html";
        http.Request.Headers.Referer = referer;
        var context = new ExceptionContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), [])
        {
            Exception = new BusinessValidationException("Name", "Hatalı.")
        };

        new BusinessRuleExceptionFilter(new TempDataDictionaryFactory(new MemoryTempDataProvider())).OnException(context);

        Assert.True(context.ExceptionHandled);
        Assert.Equal(referer, Assert.IsType<RedirectResult>(context.Result).Url);
    }

    [Theory]
    [InlineData(null, true, SpaceTabs.General)]
    [InlineData("", true, SpaceTabs.General)]
    [InlineData("bilinmeyen", true, SpaceTabs.General)]
    [InlineData("TARIFELER", false, SpaceTabs.Rates)]
    [InlineData(SpaceTabs.Address, true, SpaceTabs.Address)]
    [InlineData(SpaceTabs.Address, false, SpaceTabs.General)]
    [InlineData(SpaceTabs.ReservationRule, false, SpaceTabs.ReservationRule)]
    public void ResolveTab_FallsBackToGeneral(string? tab, bool isRoot, string expected)
        => Assert.Equal(expected, SpaceTabs.Resolve(tab, isRoot));

    [Fact]
    public void Controller_AddsNoNewPostEndpoint()
    {
        var posts = typeof(SpaceController).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<HttpPostAttribute>() != null)
            .Select(m => m.Name)
            .Order()
            .ToArray();

        Assert.Equal(
            new[] { "Activate", "Create", "Deactivate", "Delete", "Edit", "EditAddress", "EditAttributes", "EditRate" },
            posts);
    }
}
