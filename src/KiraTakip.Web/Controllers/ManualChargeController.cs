using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Models.Dtos.ManualCharge;

namespace KiraTakip.Web.Controllers;

[Authorize]
public class ManualChargeController(IManualChargeService manualChargeService, IBusinessClock clock) : Controller
{
    [Authorize(Policy = PermissionCatalog.ManualCharge.Module)]
    public async Task<IActionResult> Index(
        [FromQuery] TableQuery query,
        string? relation,
        int? leaseId)
    {
        var manualCharges = await manualChargeService.GetPageAsync(new GetManualChargesPageInput(
            query,
            relation,
            leaseId));

        ViewBag.CancelledCount = await manualChargeService.GetCancelledCountAsync();

        ViewBag.Query = query;
        ViewBag.Status = query.Status ?? "tum";
        ViewBag.Relation = relation ?? "";
        ViewBag.LeaseId = leaseId;

        return View(manualCharges);
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.ManualCharge.Module)]
    public async Task<IActionResult> Create(int? leaseId)
    {
        var viewModel = new CreateManualChargeViewModel { DueDate = clock.Today };
        await PopulateOptionsAsync(viewModel);

        if (leaseId.HasValue)
        {
            var lease = viewModel.ActiveLeases.FirstOrDefault(item => item.Id == leaseId.Value);
            if (lease != null)
            {
                viewModel.LeaseId = lease.Id;
                viewModel.TenantId = lease.TenantId;
                if (lease.Spaces.Count == 1)
                    viewModel.SpaceId = lease.Spaces[0].Id;
            }
        }

        return View(viewModel);
    }

    [HttpPost]
    [Authorize(Policy = PermissionCatalog.ManualCharge.Create)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateManualChargeViewModel viewModel)
    {
        if (!ModelState.IsValid)
        {
            await PopulateOptionsAsync(viewModel);
            return View(viewModel);
        }

        try
        {
            await manualChargeService.CreateAsync(new CreateManualChargeInput(
                viewModel.TenantId,
                viewModel.LeaseId,
                viewModel.SpaceId,
                viewModel.ChargeTypeId,
                viewModel.Description,
                viewModel.Amount,
                viewModel.IsVatApplied,
                viewModel.VatRate,
                viewModel.DueDate,
                viewModel.Note));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            await PopulateOptionsAsync(viewModel);
            return View(viewModel);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Policy = PermissionCatalog.ManualCharge.Cancel)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, CancelManualChargeViewModel viewModel)
    {
        if (!ModelState.IsValid)
        {
            var message = ModelState.Values
                .SelectMany(value => value.Errors)
                .Select(error => error.ErrorMessage)
                .FirstOrDefault(error => !string.IsNullOrWhiteSpace(error))
                ?? "İptal nedeni geçersizdir.";
            throw new BusinessException(message);
        }

        await manualChargeService.CancelAsync(new CancelManualChargeInput(
            id,
            viewModel.Reason));

        return RedirectToAction(nameof(Index));
    }

    private async Task PopulateOptionsAsync(CreateManualChargeViewModel viewModel)
    {
        viewModel.ActiveLeases = await manualChargeService.GetActiveLeasesAsync();
        viewModel.ChargeTypes = await manualChargeService.GetManualChargeTypesAsync();
        viewModel.Spaces = await manualChargeService.GetActiveSpacesAsync();
    }
}
