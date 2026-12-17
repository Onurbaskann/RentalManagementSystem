using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Web.Feedback;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Web.Controllers;

[Authorize]
[Route("Admin/ReferenceRate")]
public class AdminReferenceRateController(IReferenceRateService referenceRateService) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = PermissionCatalog.ReferenceRate.Module)]
    public async Task<IActionResult> Index([FromQuery] ReferenceRateType? type)
        => View(new ReferenceRateIndexViewModel
        {
            RateType = type,
            Items = await referenceRateService.GetListAsync(new ListReferenceRatesInput(type))
        });

    [HttpGet("Form")]
    [Authorize(Policy = PermissionCatalog.ReferenceRate.Module)]
    public async Task<IActionResult> Form([FromQuery] int? id, [FromQuery] ReferenceRateType? type)
    {
        if (id is not { } rateId)
            return View(new ReferenceRateFormViewModel { RateType = type ?? ReferenceRateType.Kdv });

        var rate = await referenceRateService.GetAsync(new GetReferenceRateInput(rateId));
        if (rate == null) return NotFound();

        return View(new ReferenceRateFormViewModel
        {
            Id = rate.Id,
            RateType = rate.RateType,
            Year = rate.Year,
            Month = rate.Month,
            Value = rate.Value
        });
    }

    [HttpPost("Save")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.ReferenceRate.Save)]
    public async Task<IActionResult> Save(ReferenceRateFormViewModel model)
    {
        if (!ModelState.IsValid)
            return View(nameof(Form), model);

        try
        {
            await referenceRateService.SaveAsync(
                new SaveReferenceRateInput(model.Id, model.RateType, model.Year, model.Month, model.Value));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            return View(nameof(Form), model);
        }

        TempData[FeedbackTempDataKeys.SuccessMessage] = "Oran kaydedildi.";
        return RedirectToAction(nameof(Index), new { type = model.RateType });
    }

    [HttpPost("Delete/{id}")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.ReferenceRate.Delete)]
    public async Task<IActionResult> Delete(int id)
    {
        await referenceRateService.DeleteAsync(new DeleteReferenceRateInput(id));
        TempData[FeedbackTempDataKeys.SuccessMessage] = "Oran silindi.";
        return RedirectToAction(nameof(Index));
    }
}
