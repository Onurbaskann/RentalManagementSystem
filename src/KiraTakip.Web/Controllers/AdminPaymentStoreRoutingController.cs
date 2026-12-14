using KiraTakip.Authorization;
using KiraTakip.Web.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Web.Controllers;

[Authorize]
[Route("Admin/PaymentStoreRouting")]
[RequireOnlinePaymentEnabled]
public class AdminPaymentStoreRoutingController(IPaymentStoreRoutingService routingService) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = PermissionCatalog.PaymentRouting.Module)]
    public async Task<IActionResult> Index([FromQuery] TableQuery query, [FromQuery] int? chargeTypeId)
    {
        var model = await BuildViewModelAsync(
            query,
            new PaymentStoreRoutingFormViewModel
            {
                ChargeTypeId = chargeTypeId.GetValueOrDefault()
            },
            chargeTypeId);
        return View(model);
    }

    [HttpPost("Save")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.PaymentRouting.Save)]
    public async Task<IActionResult> Save(PaymentStoreRoutingFormViewModel model)
    {
        if (!ModelState.IsValid)
            return View(nameof(Index), await BuildViewModelAsync(new TableQuery(), model, model.ChargeTypeId));

        try
        {
            await routingService.UpsertAsync(new UpsertPaymentStoreRoutingInput(
                model.ChargeTypeId,
                model.SpaceId,
                model.StoreId));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            return View(nameof(Index), await BuildViewModelAsync(new TableQuery(), model, model.ChargeTypeId));
        }

        TempData["Success"] = "Ödeme yönlendirmesi kaydedildi.";
        return RedirectToAction(nameof(Index), new { chargeTypeId = model.ChargeTypeId });
    }

    [HttpPost("Deactivate/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.PaymentRouting.Deactivate)]
    public async Task<IActionResult> Deactivate(int id)
    {
        int chargeTypeId;
        try
        {
            chargeTypeId = await routingService.DeactivateOverrideAsync(new DeactivatePaymentStoreOverrideInput(id));
        }
        catch (BusinessException exception)
        {
            TempData["Error"] = exception.Message;
            var failedChargeTypeId = await routingService.GetOverrideChargeTypeIdAsync(new GetPaymentStoreOverrideChargeTypeInput(id));
            return failedChargeTypeId.HasValue
                ? RedirectToAction(nameof(Index), new { chargeTypeId = failedChargeTypeId.Value })
                : RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "Yönlendirme kaldırıldı. Bu kapsamdaki yeni ödemeler bir üst kapsamın mağazasına yönlendirilecek.";
        return RedirectToAction(nameof(Index), new { chargeTypeId });
    }

    private async Task<PaymentStoreRoutingIndexViewModel> BuildViewModelAsync(
        TableQuery query,
        PaymentStoreRoutingFormViewModel form,
        int? chargeTypeId)
    {
        var data = await routingService.GetManagementDataAsync(query);
        var option = chargeTypeId.HasValue
            ? data.ChargeTypes.FirstOrDefault(item => item.Id == chargeTypeId)
            : null;
        var guide = option is null
            ? null
            : new ChargeTypeSetupGuideViewModel(
                option.Id,
                option.Name,
                option.IsActive,
                await routingService.HasUsableDefaultAsync(new CheckUsableDefaultPaymentStoreInput(option.Id)));

        return new PaymentStoreRoutingIndexViewModel
        {
            Query = query,
            Data = data,
            Form = form,
            Guide = guide
        };
    }
}
