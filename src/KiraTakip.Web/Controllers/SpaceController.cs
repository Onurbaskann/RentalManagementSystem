using KiraTakip.Authorization;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Reservation;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Web.Authorization;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.RateHierarchy;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Tenants;
using KiraTakip.Web.Feedback;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace KiraTakip.Web.Controllers;

[Authorize]
[Route("Space")]
public class SpaceController(
    ISpaceService spaceService,
    ISpaceTypeService spaceTypeService,
    ISpaceAttributeService spaceAttributeService,
    ISpaceRateService spaceRateService,
    ITenantCategoryService tenantCategoryService,
    IChargeTypeService chargeTypeService,
    IRateHierarchyService rateHierarchyService,
    ILeaseService leaseService,
    IReservationService reservationService,
    ICurrentUserPermissionService permissionService) : Controller
{
    private const string NodeQuery = "node";
    private const string TabQuery = "tab";

    [HttpGet("")]
    [Authorize(Policy = PermissionCatalog.Space.Module)]
    public async Task<IActionResult> Index([FromQuery] TableQuery query)
        => View(new SpaceIndexViewModel { Page = await spaceService.GetRootPageAsync(query), Query = query });

    [HttpGet("Create")]
    [Authorize(Policy = PermissionCatalog.Space.Module)]
    public async Task<IActionResult> Create([FromQuery] int? parentId, [FromQuery] int? rootId)
    {
        if (parentId == null && !await spaceService.CanCreateRootAsync()) return Forbid();
        return View(await BuildCreateAsync(new SpaceFormViewModel { ParentId = parentId, RootId = rootId ?? parentId ?? 0 }));
    }

    [HttpGet("Edit/{id}")]
    [Authorize(Policy = PermissionCatalog.Space.Module)]
    public async Task<IActionResult> Edit(int id, [FromQuery] int? rootId)
        => View(await BuildEditAsync(id, rootId ?? id));

    [HttpGet("{id}")]
    [Authorize(Policy = PermissionCatalog.Space.Module)]
    public async Task<IActionResult> Tree(
        int id,
        [FromQuery(Name = NodeQuery)] int? nodeId,
        [FromQuery(Name = TabQuery)] string? tab,
        [FromQuery] TableQuery? query = null)
    {
        var model = await BuildTreeAsync(id, nodeId ?? id, string.IsNullOrWhiteSpace(tab) ? null : tab, new SpaceRateFormViewModel { RootId = id }, query);
        return model == null ? NotFound() : View(model);
    }

    private async Task<SpaceTreeViewModel?> BuildTreeAsync(
        int rootId, int selectedId, string? requestedTab, SpaceRateFormViewModel rateForm, TableQuery? query = null)
    {
        var tree = await spaceService.GetTreeAsync(new GetSpaceTreeInput(rootId));
        var breadcrumb = SpaceTreeNodes.FindPath(tree, selectedId);
        if (breadcrumb == null) return null;
        var tab = requestedTab == null
            ? breadcrumb[^1].Children.Count > 0 ? SpaceTabs.Children : SpaceTabs.General
            : SpaceTabs.Resolve(requestedTab);

        var selected = await spaceService.GetDetailAsync(new GetSpaceDetailInput(selectedId));
        var attributes = await spaceAttributeService.GetListAsync();
        var values = await spaceAttributeService.GetValuesAsync(new GetSpaceAttributeValuesInput(selectedId));
        var categories = await tenantCategoryService.GetTenantCategoriesAsync();
        var chargeTypes = await chargeTypeService.GetListAsync();
        var address = await spaceService.GetAddressAsync(new GetSpaceAddressInput(selectedId));
        string? addressSourceName = null;
        if (address == null && selectedId != rootId)
        {
            address = await spaceService.GetAddressAsync(new GetSpaceAddressInput(rootId));
            if (address != null) addressSourceName = tree.Name;
        }

        query ??= new TableQuery();
        var canViewLeases = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.Module);
        var canViewReservations = await permissionService.HasPermissionAsync(PermissionCatalog.Reservation.Module);
        var descendantIds = SpaceTreeNodes.Flatten(breadcrumb[^1]).Select(n => n.Id).ToList();
        var readDescendantTariffs = tab == SpaceTabs.Rates && breadcrumb[^1].Children.Count > 0;

        return new SpaceTreeViewModel
        {
            CanCreateReservationRule = await permissionService.HasPermissionAsync(PermissionCatalog.ReservationRateRule.Create),
            CanEditReservationRule = await permissionService.HasPermissionAsync(PermissionCatalog.ReservationRateRule.Edit),
            CanViewTenants = await permissionService.HasPermissionAsync(PermissionCatalog.Tenant.Module),
            DescendantRates = readDescendantTariffs ? await spaceRateService.GetDescendantRatesAsync(new GetSpaceDescendantRatesInput(selectedId)) : [],
            DescendantReservationRules = readDescendantTariffs ? await spaceService.GetDescendantReservationRulesAsync(new GetSpaceDescendantReservationRulesInput(selectedId)) : [],
            ChargeTypeBehaviors = chargeTypes.ToDictionary(c => c.Id, c => c.Behavior),
            CanViewLeases = canViewLeases,
            CanViewReservations = canViewReservations,
            CanCreateLease = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.Create)
                || await permissionService.HasPermissionAsync(PermissionCatalog.Lease.CreateGroup),
            CanCreateReservation = await permissionService.HasPermissionAsync(PermissionCatalog.Reservation.Create),
            ListQuery = query,
            LeaseSummaries = canViewLeases && descendantIds.Count > 0
                ? await leaseService.GetSpaceLeaseSummariesAsync(new GetSpaceLeaseSummariesInput(descendantIds))
                : new Dictionary<int, SpaceLeaseSummaryDto>(),
            LeaseCount = canViewLeases ? await leaseService.GetSpaceLeaseCountAsync(new GetSpaceLeaseCountInput(selectedId)) : 0,
            ReservationCount = canViewReservations
                ? await reservationService.GetSpaceReservationCountAsync(new GetSpaceReservationCountInput(selectedId))
                : 0,
            LeasePage = canViewLeases && tab == SpaceTabs.Leases
                ? await leaseService.GetSpaceLeasesPageAsync(new GetSpaceLeasesPageInput(selectedId, query))
                : null,
            ReservationPage = canViewReservations && tab == SpaceTabs.Reservations
                ? await reservationService.GetSpaceReservationsPageAsync(new GetSpaceReservationsPageInput(selectedId, query))
                : null,
            Tree = tree,
            SelectedNode = breadcrumb[^1],
            Breadcrumb = breadcrumb,
            ActiveTab = tab,
            ReservationRule = await spaceService.GetReservationRuleAsync(new GetSpaceReservationRuleInput(selectedId)),
            Selected = selected,
            History = await spaceService.GetHistoryAsync(new GetSpaceHistoryInput(selectedId)),
            Address = address,
            AddressSourceName = addressSourceName,
            Attributes = attributes.Where(a => values.Any(v => v.AttributeDefinitionId == a.Id)).ToList(),
            AttributeValues = values.ToDictionary(v => v.AttributeDefinitionId, v => v.Value),
            Rates = await spaceRateService.GetListAsync(new GetSpaceRatesInput(selectedId)),
            TenantCategoryNames = categories.ToDictionary(c => c.Id, c => c.Name),
            ChargeTypeNames = chargeTypes.ToDictionary(c => c.Id, c => c.Name),
            ParentRate = (await rateHierarchyService.GetParentForAsync(new GetParentRateInput(RateHierarchyLayer.Space, selectedId))).ToViewModel(),
            RateForm = rateForm,
            DefaultKdvRate = tab == SpaceTabs.Rates ? await spaceRateService.GetDefaultKdvRateAsync() : null
        };
    }

    [HttpPost("Create")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Space.Create)]
    public async Task<IActionResult> Create(SpaceFormViewModel model)
    {
        ValidateParentId(model);
        if (!ModelState.IsValid)
        {
            if (model.ParentId == null && !await spaceService.CanCreateRootAsync())
                return Forbid();
            return View(nameof(Create), await BuildCreateAsync(model));
        }

        try
        {
            var address = model.ParentId == null
                ? new SpaceAddressInput(model.City, model.District, model.Neighborhood, model.Address)
                : null;
            var result = await spaceService.CreateAsync(new CreateSpaceInput(
                model.ParentId, model.SpaceTypeId, model.Code, model.Name, model.SortOrder, model.Description,
                model.Area, model.Usage, address));
            SetSuccess("Alan eklendi.", result.Warnings);
            return model.ParentId is int parentId
                ? RedirectToTree(model.RootId, parentId, SpaceTabs.Children)
                : RedirectToTree(result.Id, result.Id, SpaceTabs.General);
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            return View(nameof(Create), await BuildCreateAsync(model));
        }
    }

    [HttpPost("Edit/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Space.Edit)]
    public async Task<IActionResult> Edit(int id, SpaceFormViewModel model)
    {
        ValidateParentId(model);
        if (!ModelState.IsValid)
            return View(nameof(Edit), await BuildEditAsync(id, model.RootId > 0 ? model.RootId : id, form: model));

        try
        {
            var result = await spaceService.UpdateAsync(new UpdateSpaceInput(
                id, model.ParentId, model.SpaceTypeId, model.Name, model.SortOrder, model.Description,
                model.Area, model.Usage));
            SetSuccess("Alan güncellendi.", result.Warnings);
            return RedirectToTree(model.RootId, id, SpaceTabs.General);
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            return View(nameof(Edit), await BuildEditAsync(id, model.RootId, form: model));
        }
    }

    [HttpPost("Deactivate/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Space.Deactivate)]
    public async Task<IActionResult> Deactivate(int id, int rootId)
    {
        await spaceService.DeactivateAsync(new DeactivateSpaceInput(id));
        SetSuccess("Alan ve alt alanları pasifleştirildi.");
        return RedirectToTree(rootId, id, SpaceTabs.General);
    }

    [HttpPost("Activate/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Space.Activate)]
    public async Task<IActionResult> Activate(int id, int rootId)
    {
        await spaceService.ActivateAsync(new ActivateSpaceInput(id));
        SetSuccess("Alan etkinleştirildi. Alt alanlar tek tek etkinleştirilmelidir.");
        return RedirectToTree(rootId, id, SpaceTabs.General);
    }

    [HttpGet("Delete/{id}")]
    [Authorize(Policy = PermissionCatalog.Space.Module)]
    public async Task<IActionResult> DeletePreview(int id, int rootId)
        => View("Delete", new SpaceDeleteViewModel
        {
            RootId = rootId,
            Detail = await spaceService.GetDetailAsync(new GetSpaceDetailInput(id)),
            Preview = await spaceService.GetDeletePreviewAsync(new GetSpaceDeletePreviewInput(id))
        });

    [HttpPost("Delete/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Space.Delete)]
    public async Task<IActionResult> Delete(int id, int rootId)
    {
        await spaceService.DeleteAsync(new DeleteSpaceInput(id));
        SetSuccess("Alan silindi.");
        return id == rootId
            ? RedirectToAction(nameof(Index))
            : RedirectToAction(nameof(Tree), new { id = rootId.ToHashId() });
    }

    [HttpPost("EditRate/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Space.EditRate)]
    public async Task<IActionResult> EditRate(int id, SpaceRateFormViewModel model)
    {
        if (model.Operation is not (SpaceRateOperations.Save or SpaceRateOperations.Delete))
            ModelState.AddModelError(nameof(model.Operation), "Tarife işlemi geçersiz.");
        if (model.Operation == SpaceRateOperations.Delete && model.RateId <= 0
            && ModelState.GetFieldValidationState(nameof(model.RateId)) != ModelValidationState.Invalid)
            ModelState.AddModelError(nameof(model.RateId), "Silinecek tarife seçilmelidir.");

        if (!ModelState.IsValid)
            return await RateFormWithErrorsAsync(id, model);

        if (model.Operation == SpaceRateOperations.Delete)
        {
            await spaceRateService.DeleteAsync(new DeleteSpaceRateInput(id, model.RateId));
            SetSuccess("Tarife silindi.");
        }
        else
        {
            try
            {
                await spaceRateService.SaveAsync(new SpaceRateInput(
                    id, model.TenantCategoryId, model.ChargeTypeId, model.CalculationMethod, model.UnitValue, model.KdvRate));
                SetSuccess("Tarife kaydedildi.");
            }
            catch (BusinessValidationException exception)
            {
                ModelState.AddModelError(exception.Field, exception.Message);
                return await RateFormWithErrorsAsync(id, model);
            }
        }
        return RedirectToTree(model.RootId, id, SpaceTabs.Rates);
    }

    [HttpPost("EditAddress/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Space.EditAddress)]
    public async Task<IActionResult> EditAddress(int id, SpaceAddressFormViewModel model)
    {
        if (!ModelState.IsValid)
            return View(nameof(Edit), await BuildEditAsync(id, model.RootId > 0 ? model.RootId : id, address: model));

        try
        {
            await spaceService.UpdateAddressAsync(new UpdateSpaceAddressInput(id, new SpaceAddressInput(model.City, model.District, model.Neighborhood, model.Address)));
            SetSuccess("Adres güncellendi.");
            return RedirectToEdit(model.RootId, id);
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            return View(nameof(Edit), await BuildEditAsync(id, model.RootId, address: model));
        }
    }

    [HttpPost("EditAttributes/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Space.EditAttributes)]
    public async Task<IActionResult> EditAttributes(int id, SpaceAttributesFormViewModel model)
    {
        for (var index = 0; index < model.Values.Count; index++)
        {
            if (model.Values[index].AttributeDefinitionId <= 0)
                ModelState.TryAddModelError($"{nameof(model.Values)}[{index}].{nameof(SpaceAttributeValueFormItem.AttributeDefinitionId)}",
                    "Özellik kimliği geçersiz.");
        }

        if (!ModelState.IsValid)
            return View(nameof(Edit), await BuildEditAsync(id, model.RootId > 0 ? model.RootId : id, attributes: model));

        try
        {
            await spaceAttributeService.SaveValuesAsync(
                new SaveSpaceAttributeValuesInput(id, model.Values.Select(v => new SpaceAttributeValueInput(v.AttributeDefinitionId, v.Value)).ToList()));
            SetSuccess("Özellikler kaydedildi.");
            return RedirectToEdit(model.RootId, id);
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            return View(nameof(Edit), await BuildEditAsync(id, model.RootId, attributes: model));
        }
    }

    private void ValidateParentId(SpaceFormViewModel form)
    {
        var field = nameof(form.ParentId);
        if (form.ParentId.GetValueOrDefault() <= 0
            && ModelState.TryGetValue(field, out var entry)
            && !string.IsNullOrWhiteSpace(entry.AttemptedValue)
            && entry.Errors.Count == 0)
            ModelState.AddModelError(field, "Üst alan kimliği geçersiz.");
    }

    private async Task<IActionResult> RateFormWithErrorsAsync(int id, SpaceRateFormViewModel form)
    {
        var view = await BuildTreeAsync(form.RootId > 0 ? form.RootId : id, id, SpaceTabs.Rates, form);
        return view == null ? NotFound() : View(nameof(Tree), view);
    }

    private async Task<SpaceCreateViewModel> BuildCreateAsync(SpaceFormViewModel form)
        => new()
        {
            Form = form,
            Types = (await spaceTypeService.GetListAsync()).Where(t => t.IsActive).ToList(),
            ParentName = form.ParentId is int parentId ? (await spaceService.GetDetailAsync(new GetSpaceDetailInput(parentId))).Name : null
        };

    private async Task<SpaceEditViewModel> BuildEditAsync(
        int id,
        int rootId,
        SpaceFormViewModel? form = null,
        SpaceAddressFormViewModel? address = null,
        SpaceAttributesFormViewModel? attributes = null)
    {
        var detail = await spaceService.GetDetailAsync(new GetSpaceDetailInput(id));
        var storedAddress = await spaceService.GetAddressAsync(new GetSpaceAddressInput(id));
        var definitions = await spaceAttributeService.GetListAsync();
        var values = await spaceAttributeService.GetValuesAsync(new GetSpaceAttributeValuesInput(id));
        var types = await spaceTypeService.GetListAsync();
        var recommendedIds = types.FirstOrDefault(t => t.Id == detail.SpaceTypeId)?.DefaultAttributeIds.ToHashSet() ?? [];
        var visibleAttributes = definitions
            .Where(a => a.IsActive || values.Any(v => v.AttributeDefinitionId == a.Id))
            .OrderByDescending(a => recommendedIds.Contains(a.Id))
            .ToList();
        var current = attributes != null
            ? attributes.Values.GroupBy(v => v.AttributeDefinitionId).ToDictionary(g => g.Key, g => g.Last().Value ?? string.Empty)
            : values.ToDictionary(v => v.AttributeDefinitionId, v => v.Value);
        return new SpaceEditViewModel
        {
            Id = id,
            RootId = rootId,
            SpaceName = detail.Name,
            SpaceCode = detail.Code,
            IsRoot = detail.ParentId == null,
            Form = form ?? new SpaceFormViewModel
            {
                RootId = rootId,
                ParentId = detail.ParentId,
                SpaceTypeId = detail.SpaceTypeId,
                Code = detail.Code,
                Name = detail.Name,
                SortOrder = detail.SortOrder,
                Description = detail.Description,
                Area = detail.Area,
                Usage = detail.Usage
            },
            Types = types.Where(t => t.IsActive || t.Id == detail.SpaceTypeId).ToList(),
            Address = address ?? new SpaceAddressFormViewModel
            {
                RootId = rootId,
                City = storedAddress?.City ?? string.Empty,
                District = storedAddress?.District ?? string.Empty,
                Neighborhood = storedAddress?.Neighborhood ?? string.Empty,
                Address = storedAddress?.Address ?? string.Empty
            },
            Attributes = visibleAttributes,
            AttributeValues = current,
            RecommendedAttributeIds = recommendedIds,
            AreaLocked = (await spaceService.GetEditLockInfoAsync(new GetSpaceEditLockInfoInput(id))).HasOpenLeaseForAreaLock
        };
    }

    private RedirectToActionResult RedirectToTree(int rootId, int nodeId, string tab)
        => RedirectToAction(nameof(Tree), new { id = rootId.ToHashId(), node = nodeId.ToHashId(), tab });

    private RedirectToActionResult RedirectToEdit(int rootId, int id)
        => RedirectToAction(nameof(Edit), new { id = id.ToHashId(), rootId = rootId.ToHashId() });

    private void SetSuccess(string message, IReadOnlyList<SpaceChangeWarning>? warnings = null)
    {
        TempData[FeedbackTempDataKeys.SuccessMessage] = message;
        if (warnings is { Count: > 0 })
            TempData[FeedbackTempDataKeys.WarningMessage] = string.Join(" ", warnings.Select(SpaceDisplay.Warning));
    }
}
