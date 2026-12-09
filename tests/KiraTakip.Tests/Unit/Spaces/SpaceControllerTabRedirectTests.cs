using System.Reflection;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Hashids;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Web.Authorization;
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

    private static SpaceTreeNodeDto TreeWithChild()
    {
        var root = new SpaceTreeNodeDto { Id = RootId, Name = "Kök", Code = "K0" };
        root.Children.Add(new SpaceTreeNodeDto { Id = NodeId, ParentId = RootId, Name = "Üst Alan", Code = "K1" });
        return root;
    }

    public class StubService<T> : DispatchProxy where T : class
    {
        private string? _throwOn;
        private Exception? _exception;
        private bool _canCreateRoot;
        private List<string>? _calls;

        public static T Create(string? throwOn = null, Exception? exception = null, bool canCreateRoot = false, List<string>? calls = null)
        {
            var proxy = Create<T, StubService<T>>();
            var stub = (StubService<T>)(object)proxy;
            stub._throwOn = throwOn;
            stub._exception = exception;
            stub._canCreateRoot = canCreateRoot;
            stub._calls = calls;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            _calls?.Add(targetMethod!.Name);
            if (targetMethod!.Name == _throwOn)
                throw _exception!;

            var returnType = targetMethod.ReturnType;
            if (returnType == typeof(Task))
                return Task.CompletedTask;

            var resultType = returnType.GetGenericArguments()[0];
            object? value = resultType == typeof(SpaceSaveResult)
                ? new SpaceSaveResult(NodeId, [])
                : resultType == typeof(SpaceDetailDto)
                    ? new SpaceDetailDto(NodeId, RootId, 1, "K1", "Üst Alan", 1, null, 10m, SpaceUsage.Rentable, true, 1)
                    : resultType == typeof(SpaceAddressInput)
                        ? (args![0] is GetSpaceAddressInput { SpaceId: RootId } ? new SpaceAddressInput("Ankara", "Çankaya", "Kızılay", "Sok. 1") : null)
                    : resultType == typeof(SpaceEditLockInfoDto)
                        ? new SpaceEditLockInfoDto(_canCreateRoot)
                    : resultType == typeof(SpaceTreeNodeDto)
                        ? TreeWithChild()
                        : resultType == typeof(bool)
                            ? _canCreateRoot
                            : resultType.IsValueType || resultType.GetConstructor(Type.EmptyTypes) != null ? Activator.CreateInstance(resultType) : null;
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

    private static SpaceController CreateController(
        string? throwOn = null, Exception? exception = null, bool canCreateRoot = false, bool throwOnAttributes = false, bool throwOnRate = false,
        List<string>? calls = null, bool permitted = false)
    {
        var httpContext = new DefaultHttpContext();
        return new SpaceController(
            StubService<ISpaceService>.Create(throwOnAttributes || throwOnRate ? null : throwOn, exception, canCreateRoot || permitted, calls),
            StubService<ISpaceTypeService>.Create(),
            StubService<ISpaceAttributeService>.Create(throwOnAttributes ? throwOn : null, exception, calls: calls),
            StubService<ISpaceRateService>.Create(throwOnRate ? throwOn : null, exception, calls: calls),
            StubService<ITenantCategoryService>.Create(),
            StubService<IChargeTypeService>.Create(),
            StubService<IRateHierarchyService>.Create(),
            StubService<ILeaseService>.Create(),
            StubService<IReservationService>.Create(),
            StubService<ICurrentUserPermissionService>.Create(canCreateRoot: permitted))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new MemoryTempDataProvider())
        };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Edit_Get_WritesAreaLockToViewModel(bool permitted)
    {
        var view = Assert.IsType<ViewResult>(await CreateController(permitted: permitted).Edit(NodeId, RootId));

        var model = Assert.IsType<SpaceEditViewModel>(view.Model);
        Assert.Equal(permitted, model.AreaLocked);
    }

    private static void AssertRedirect(IActionResult result, int rootId, int nodeId, string tab)
    {
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(SpaceController.Tree), redirect.ActionName);
        Assert.Equal(rootId.ToHashId(), redirect.RouteValues!["id"]);
        Assert.Equal(nodeId.ToHashId(), redirect.RouteValues["node"]);
        Assert.Equal(tab, redirect.RouteValues["tab"]);
    }

    private static void AssertEditRedirect(IActionResult result, int rootId, int id)
    {
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(SpaceController.Edit), redirect.ActionName);
        Assert.Equal(id.ToHashId(), redirect.RouteValues!["id"]);
        Assert.Equal(rootId.ToHashId(), redirect.RouteValues["rootId"]);
    }

    [Fact]
    public async Task Edit_Success_ReturnsToGeneralTab()
        => AssertRedirect(
            await CreateController().Edit(NodeId, new SpaceFormViewModel { RootId = RootId }), RootId, NodeId, SpaceTabs.General);

    [Fact]
    public async Task CreateChild_Success_ReturnsToChildrenTabOfParent()
        => AssertRedirect(
            await CreateController().Create(new SpaceFormViewModel { RootId = RootId, ParentId = 3 }), RootId, 3, SpaceTabs.Children);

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
            await CreateController().EditRate(NodeId, new SpaceRateFormViewModel { RootId = RootId, Operation = operation, RateId = 5 }),
            RootId, NodeId, SpaceTabs.Rates);

    [Theory]
    [InlineData("UnitValue")]
    [InlineData("KdvRate")]
    [InlineData("SpaceId")]
    public async Task EditRate_ValidationError_RendersTreeRatesTabWithSameFormAndFieldError(string field)
    {
        var controller = CreateController(
            nameof(ISpaceRateService.SaveAsync), new BusinessValidationException(field, "Tarife hatalı."), throwOnRate: true);
        var form = new SpaceRateFormViewModel { RootId = RootId, UnitValue = 12.5m, KdvRate = 20m };

        var view = Assert.IsType<ViewResult>(await controller.EditRate(NodeId, form));

        Assert.Equal(nameof(SpaceController.Tree), view.ViewName);
        var model = Assert.IsType<SpaceTreeViewModel>(view.Model);
        Assert.Same(form, model.RateForm);
        Assert.Equal(SpaceTabs.Rates, model.ActiveTab);
        Assert.Equal(NodeId, model.SelectedNode.Id);
        Assert.Contains("Tarife hatalı.", controller.ModelState[field]!.Errors.Select(e => e.ErrorMessage));
    }

    [Fact]
    public async Task EditRate_Delete_DoesNotCatchServiceErrors()
    {
        var controller = CreateController(
            nameof(ISpaceRateService.DeleteAsync), new BusinessValidationException("RateId", "Silinemez."), throwOnRate: true);

        await Assert.ThrowsAsync<BusinessValidationException>(
            () => controller.EditRate(NodeId, new SpaceRateFormViewModel { RootId = RootId, Operation = SpaceRateOperations.Delete, RateId = 5 }));
    }

    [Theory]
    [InlineData(nameof(SpaceController.Create), nameof(ISpaceService.CreateAsync))]
    [InlineData(nameof(SpaceController.Edit), nameof(ISpaceService.UpdateAsync))]
    [InlineData(nameof(SpaceController.EditAddress), nameof(ISpaceService.UpdateAddressAsync))]
    [InlineData(nameof(SpaceController.EditAttributes), nameof(ISpaceAttributeService.SaveValuesAsync))]
    public async Task SpaceForms_WithBindingError_DoNotCallWriteService(string action, string writeMethod)
    {
        var calls = new List<string>();
        var controller = CreateController(calls: calls, canCreateRoot: true);
        controller.ModelState.SetModelValue("SortOrder", "hatalı", "hatalı");
        controller.ModelState.AddModelError("SortOrder", "Geçersiz değer.");

        var result = action switch
        {
            nameof(SpaceController.Create) => await controller.Create(new SpaceFormViewModel()),
            nameof(SpaceController.Edit) => await controller.Edit(NodeId, new SpaceFormViewModel { RootId = RootId }),
            nameof(SpaceController.EditAddress) => await controller.EditAddress(NodeId, new SpaceAddressFormViewModel { RootId = RootId }),
            _ => await controller.EditAttributes(NodeId, new SpaceAttributesFormViewModel { RootId = RootId })
        };

        Assert.IsType<ViewResult>(result);
        Assert.DoesNotContain(writeMethod, calls);
        Assert.Equal("hatalı", controller.ModelState["SortOrder"]!.AttemptedValue);
    }

    [Theory]
    [InlineData("Unknown", 3, "Operation")]
    [InlineData(SpaceRateOperations.Delete, 0, "RateId")]
    public async Task EditRate_WithInvalidOperationOrRateId_DoesNotSaveOrDelete(string operation, int rateId, string field)
    {
        var calls = new List<string>();
        var controller = CreateController(calls: calls);
        var form = new SpaceRateFormViewModel { RootId = RootId, Operation = operation, RateId = rateId };

        var result = Assert.IsType<ViewResult>(await controller.EditRate(NodeId, form));

        Assert.Equal(SpaceTabs.Rates, Assert.IsType<SpaceTreeViewModel>(result.Model).ActiveTab);
        Assert.True(controller.ModelState.ContainsKey(field));
        Assert.DoesNotContain(nameof(ISpaceRateService.SaveAsync), calls);
        Assert.DoesNotContain(nameof(ISpaceRateService.DeleteAsync), calls);
    }

    [Fact]
    public async Task Create_WithUnboundParentHash_DoesNotCreateRoot()
    {
        var calls = new List<string>();
        var controller = CreateController(calls: calls, canCreateRoot: true);
        controller.ModelState.SetModelValue(nameof(SpaceFormViewModel.ParentId), "invalid-id", "invalid-id");

        Assert.IsType<ViewResult>(await controller.Create(new SpaceFormViewModel()));

        Assert.DoesNotContain(nameof(ISpaceService.CreateAsync), calls);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task EditAttributes_WithUnboundAttributeId_DoesNotSave()
    {
        var calls = new List<string>();
        var controller = CreateController(calls: calls);
        var form = new SpaceAttributesFormViewModel
        {
            RootId = RootId,
            Values = [new() { Value = "Gönderilen değer" }]
        };

        Assert.IsType<ViewResult>(await controller.EditAttributes(NodeId, form));

        Assert.DoesNotContain(nameof(ISpaceAttributeService.SaveValuesAsync), calls);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task TreeGet_BuildsBreadcrumbFromTreeRootToSelectedNode()
    {
        var view = Assert.IsType<ViewResult>(await CreateController().Tree(RootId, NodeId, "rezervasyon"));

        var model = Assert.IsType<SpaceTreeViewModel>(view.Model);
        Assert.Equal([RootId, NodeId], model.Breadcrumb.Select(n => n.Id));
        Assert.Equal(SpaceTabs.Rates, model.ActiveTab);
    }

    [Theory]
    [InlineData(null, NodeId, SpaceTabs.General)]
    [InlineData("", NodeId, SpaceTabs.General)]
    [InlineData(null, RootId, SpaceTabs.Children)]
    [InlineData("  ", RootId, SpaceTabs.Children)]
    [InlineData(SpaceTabs.General, RootId, SpaceTabs.General)]
    [InlineData(SpaceTabs.Rates, NodeId, SpaceTabs.Rates)]
    public async Task TreeGet_DefaultTabDependsOnChildren_ExplicitTabWins(string? tab, int nodeId, string expected)
    {
        var view = Assert.IsType<ViewResult>(await CreateController().Tree(RootId, nodeId, tab));

        Assert.Equal(expected, Assert.IsType<SpaceTreeViewModel>(view.Model).ActiveTab);
    }

    [Fact]
    public async Task TreeGet_ChildWithoutOwnAddress_ShowsTreeRootAddressWithSourceName()
    {
        var model = Assert.IsType<SpaceTreeViewModel>(Assert.IsType<ViewResult>(await CreateController().Tree(RootId, NodeId, null)).Model);

        Assert.Equal("Ankara", model.Address!.City);
        Assert.Equal("Kök", model.AddressSourceName);
    }

    [Fact]
    public async Task TreeGet_Root_ShowsOwnAddressWithoutSourceName()
    {
        var model = Assert.IsType<SpaceTreeViewModel>(Assert.IsType<ViewResult>(await CreateController().Tree(RootId, RootId, null)).Model);

        var address = Assert.IsType<SpaceAddressInput>(model.Address);
        Assert.Equal(("Ankara", "Çankaya", "Kızılay", "Sok. 1"),
            (address.City, address.District, address.Neighborhood, address.Address));
        Assert.Null(model.AddressSourceName);
    }

    [Theory]
    [InlineData(RootId, SpaceTabs.Rates, true)]
    [InlineData(RootId, SpaceTabs.General, false)]
    [InlineData(RootId, SpaceTabs.Children, false)]
    [InlineData(NodeId, SpaceTabs.Rates, false)]
    public async Task TreeGet_ReadsDescendantTariffsOnlyOnRatesTabWithChildren(int nodeId, string tab, bool expectRead)
    {
        var calls = new List<string>();

        await CreateController(calls: calls).Tree(RootId, nodeId, tab);

        Assert.Equal(expectRead, calls.Contains(nameof(ISpaceRateService.GetDescendantRatesAsync)));
        Assert.Equal(expectRead, calls.Contains(nameof(ISpaceService.GetDescendantReservationRulesAsync)));
    }

    [Fact]
    public void ParentRateMapper_FillsCategoryAndChargeTypeHashes()
    {
        var card = new KiraTakip.Models.Dtos.RateHierarchy.ParentRateCardDto("Genel", null,
            [new KiraTakip.Models.Dtos.RateHierarchy.ParentRateRowDto("Kat", "Tip", CalculationMethod.Fixed, 10m, 20m, 3, 5)]);

        var row = Assert.Single(card.ToViewModel()!.Rows);

        Assert.Equal(3.ToHashId(), row.TenantCategoryHash);
        Assert.Equal(5.ToHashId(), row.ChargeTypeHash);
    }

    [Fact]
    public async Task TreeGet_UnknownNode_ReturnsNotFound()
        => Assert.IsType<NotFoundResult>(await CreateController().Tree(RootId, 999, null));

    [Fact]
    public async Task EditAddress_Success_ReturnsToEditPage()
        => AssertEditRedirect(
            await CreateController().EditAddress(NodeId, new SpaceAddressFormViewModel { RootId = RootId }), RootId, NodeId);

    [Fact]
    public async Task EditAttributes_Success_ReturnsToEditPage()
        => AssertEditRedirect(
            await CreateController().EditAttributes(NodeId, new SpaceAttributesFormViewModel { RootId = RootId }), RootId, NodeId);

    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    public async Task Create_ValidationError_ReturnsCreateViewWithSameFormAndFieldError(int? parentId)
    {
        var exception = new BusinessValidationException("Code", "Kod kullanılıyor.");
        var controller = CreateController(nameof(ISpaceService.CreateAsync), exception);
        var form = new SpaceFormViewModel { Code = "K1", Name = "Kök", ParentId = parentId, RootId = RootId };

        var view = Assert.IsType<ViewResult>(await controller.Create(form));

        Assert.Equal(nameof(SpaceController.Create), view.ViewName);
        Assert.Same(form, Assert.IsType<SpaceCreateViewModel>(view.Model).Form);
        Assert.Contains("Kod kullanılıyor.", controller.ModelState["Code"]!.Errors.Select(e => e.ErrorMessage));
    }

    [Fact]
    public async Task Edit_ValidationError_ReturnsEditViewWithSameForm()
    {
        var controller = CreateController(nameof(ISpaceService.UpdateAsync), new BusinessValidationException("Area", "Alan hatalı."));
        var form = new SpaceFormViewModel { RootId = RootId, Name = "Ad" };

        var view = Assert.IsType<ViewResult>(await controller.Edit(NodeId, form));

        Assert.Equal(nameof(SpaceController.Edit), view.ViewName);
        Assert.Same(form, Assert.IsType<SpaceEditViewModel>(view.Model).Form);
        Assert.Contains("Alan hatalı.", controller.ModelState["Area"]!.Errors.Select(e => e.ErrorMessage));
    }

    [Fact]
    public async Task EditAddress_ValidationError_ReturnsEditViewWithSameAddress()
    {
        var controller = CreateController(nameof(ISpaceService.UpdateAddressAsync), new BusinessValidationException("Address", "Adres zorunlu."));
        var address = new SpaceAddressFormViewModel { RootId = RootId, City = "Ankara" };

        var view = Assert.IsType<ViewResult>(await controller.EditAddress(NodeId, address));

        Assert.Equal(nameof(SpaceController.Edit), view.ViewName);
        Assert.Same(address, Assert.IsType<SpaceEditViewModel>(view.Model).Address);
        Assert.Contains("Adres zorunlu.", controller.ModelState["Address"]!.Errors.Select(e => e.ErrorMessage));
    }

    [Fact]
    public async Task EditAttributes_ValidationError_ReturnsEditViewWithValuesError()
    {
        var controller = CreateController(
            nameof(ISpaceAttributeService.SaveValuesAsync), new BusinessValidationException("Values", "Değer hatalı."), throwOnAttributes: true);

        var view = Assert.IsType<ViewResult>(await controller.EditAttributes(NodeId, new SpaceAttributesFormViewModel { RootId = RootId }));

        Assert.Equal(nameof(SpaceController.Edit), view.ViewName);
        Assert.Contains("Değer hatalı.", controller.ModelState["Values"]!.Errors.Select(e => e.ErrorMessage));
    }

    [Fact]
    public async Task CreateGet_Root_IsForbiddenWithoutGlobalAccess()
        => Assert.IsType<ForbidResult>(await CreateController().Create(null, null));

    [Fact]
    public async Task CreateGet_Root_ReturnsRootFormWithGlobalAccess()
    {
        var view = Assert.IsType<ViewResult>(await CreateController(canCreateRoot: true).Create(null, null));

        var model = Assert.IsType<SpaceCreateViewModel>(view.Model);
        Assert.True(model.IsRoot);
        Assert.Null(model.ParentName);
    }

    [Fact]
    public async Task CreateGet_Child_ReturnsChildFormWithParentName()
    {
        var view = Assert.IsType<ViewResult>(await CreateController().Create(NodeId, RootId));

        var model = Assert.IsType<SpaceCreateViewModel>(view.Model);
        Assert.False(model.IsRoot);
        Assert.Equal(NodeId, model.Form.ParentId);
        Assert.Equal(RootId, model.Form.RootId);
        Assert.Equal("Üst Alan", model.ParentName);
    }

    [Fact]
    public async Task EditGet_UsesRootIdFromQueryAndFallsBackToOwnId()
    {
        var withRoot = Assert.IsType<SpaceEditViewModel>(Assert.IsType<ViewResult>(await CreateController().Edit(NodeId, rootId: RootId)).Model);
        var fallback = Assert.IsType<SpaceEditViewModel>(Assert.IsType<ViewResult>(await CreateController().Edit(NodeId, rootId: null)).Model);

        Assert.Equal(RootId, withRoot.RootId);
        Assert.Equal(NodeId, fallback.RootId);
        Assert.Equal("Üst Alan", withRoot.SpaceName);
    }

    [Theory]
    [InlineData(SpaceTabs.General)]
    [InlineData(SpaceTabs.Rates)]
    [InlineData(SpaceTabs.Children)]
    [InlineData(SpaceTabs.Leases)]
    [InlineData(SpaceTabs.Reservations)]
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
    [InlineData(null, SpaceTabs.General)]
    [InlineData("", SpaceTabs.General)]
    [InlineData("bilinmeyen", SpaceTabs.General)]
    [InlineData("TARIFELER", SpaceTabs.Rates)]
    [InlineData(SpaceTabs.Children, SpaceTabs.Children)]
    [InlineData(SpaceTabs.History, SpaceTabs.History)]
    [InlineData(SpaceTabs.Leases, SpaceTabs.Leases)]
    [InlineData(SpaceTabs.Reservations, SpaceTabs.Reservations)]
    [InlineData("SOZLESMELER", SpaceTabs.Leases)]
    [InlineData("adres", SpaceTabs.General)]
    [InlineData("ozellikler", SpaceTabs.General)]
    [InlineData("rezervasyon", SpaceTabs.Rates)]
    public void ResolveTab_FallsBackToGeneral(string? tab, string expected)
        => Assert.Equal(expected, SpaceTabs.Resolve(tab));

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
