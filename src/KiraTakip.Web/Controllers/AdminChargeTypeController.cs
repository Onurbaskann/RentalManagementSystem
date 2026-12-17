using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.ChargeType;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Charges;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Web.Controllers;

[Authorize]
[Route("Admin/ChargeType")]
public class AdminChargeTypeController(IChargeTypeService chargeTypeService) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = PermissionCatalog.ChargeType.Module)]
    public async Task<IActionResult> Index([FromQuery] TableQuery query)
    {
        var list = await chargeTypeService.GetPagedListAsync(query);
        ViewBag.Query = query;
        return View(list);
    }

    [HttpGet("Create")]
    [Authorize(Policy = PermissionCatalog.ChargeType.Module)]
    public async Task<IActionResult> Create()
    {
        var nextSortOrder = await chargeTypeService.GetNextSortOrderAsync();
        return View(new ChargeTypeFormViewModel { SortOrder = nextSortOrder });
    }

    [HttpPost("Create")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.ChargeType.Create)]
    public async Task<IActionResult> Create(ChargeTypeFormViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        try
        {
            var id = await chargeTypeService.CreateAsync(
                new CreateInput(model.Name, model.Behavior, model.SortOrder));
            return RedirectToAction(
                nameof(AdminPaymentStoreRoutingController.Index),
                "AdminPaymentStoreRouting",
                new { chargeTypeId = id });
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            return View(model);
        }

    }

    [HttpGet("Edit/{id}")]
    [Authorize(Policy = PermissionCatalog.ChargeType.Module)]
    public async Task<IActionResult> Edit(int id)
    {
        var chargeType = await chargeTypeService.GetByIdAsync(new GetChargeTypeByIdInput(id));
        if (chargeType == null) return NotFound();

        return View(ToFormVm(chargeType));
    }

    [HttpPost("Edit/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.ChargeType.Edit)]
    public async Task<IActionResult> Edit(int id, [FromForm] ChargeTypeFormViewModel model)
    {
        if (id != model.Id) return BadRequest();

        if (!ModelState.IsValid) return await RedisplayEditAsync(id, model);

        try
        {
            await chargeTypeService.UpdateAsync(
                new EditInput(id, model.Name, model.Behavior, model.SortOrder, model.IsActive));
        }
        catch (BusinessException exception) when (exception.ErrorType == ErrorType.NotFound)
        {
            return NotFound();
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            return await RedisplayEditAsync(id, model);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("ToggleStatus/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.ChargeType.ToggleStatus)]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        try
        {
            await chargeTypeService.ToggleStatusAsync(new ToggleChargeTypeStatusInput(id));
        }
        catch (BusinessException exception) when (exception.ErrorType == ErrorType.NotFound)
        {
            return NotFound();
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("ChangeSortOrder/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.ChargeType.ChangeSortOrder)]
    public async Task<IActionResult> ChangeSortOrder(int id, int newSortOrder)
    {
        try
        {
            await chargeTypeService.ChangeSortOrderAsync(new ChangeChargeTypeSortOrderInput(id, newSortOrder));
        }
        catch (BusinessException exception) when (exception.ErrorType == ErrorType.NotFound)
        {
            return NotFound();
        }
        catch (BusinessValidationException exception)
        {
            TempData["Error"] = exception.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> RedisplayEditAsync(int id, ChargeTypeFormViewModel model)
    {
        var chargeType = await chargeTypeService.GetByIdAsync(new GetChargeTypeByIdInput(id));
        if (chargeType == null) return NotFound();

        model.IsSystem = chargeType.IsSystem;
        ModelState.SetModelValue(nameof(model.IsSystem), model.IsSystem, model.IsSystem.ToString());
        if (model.IsSystem)
        {
            model.Behavior = chargeType.Behavior;
            ModelState.SetModelValue(nameof(model.Behavior), model.Behavior, model.Behavior.ToString());
        }

        return View(model);
    }

    private static ChargeTypeFormViewModel ToFormVm(ChargeTypeEditDto e) => new()
    {
        Id = e.Id,
        Name = e.Name,
        Behavior = e.Behavior,
        SortOrder = e.SortOrder,
        IsActive = e.IsActive,
        IsSystem = e.IsSystem
    };
}
