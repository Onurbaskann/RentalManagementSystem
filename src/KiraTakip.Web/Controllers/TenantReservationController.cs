using KiraTakip.Web.Authorization;
using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Reservations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Models.Dtos.Reservation;

namespace KiraTakip.Web.Controllers;

[Authorize(Policy = "TenantUser")]
[Authorize(Policy = PermissionCatalog.TenantPortal.Reservation.Module)]
[RequireKiraciId]
[Route("Tenant/MyReservations")]
public class TenantReservationController(
    IReservationService reservationService,
    ICurrentUserContext currentUserContext,
    IBusinessClock clock) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] TableQuery query)
    {
        var tenantId = currentUserContext.TenantId!.Value;
        var list = await reservationService.GetTenantReservationsPageAsync(
            new GetTenantReservationsPageInput(
                tenantId,
                query));
        ViewBag.Query = query;
        return View(list);
    }

    [HttpGet("Create")]
    [Authorize(Policy = PermissionCatalog.TenantPortal.Reservation.Module)]
    public async Task<IActionResult> Create()
    {
        var viewModel = new TenantReservationCreateViewModel
        {
            StartDate = clock.Today.AddDays(1).AddHours(9),
            EndDate = clock.Today.AddDays(1).AddHours(10)
        };
        await PopulateCreateOptionsAsync(viewModel);
        return View(viewModel);
    }

    [HttpPost("Create")]
    [Authorize(Policy = PermissionCatalog.TenantPortal.Reservation.Create)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(TenantReservationCreateViewModel viewModel)
    {
        if (!ModelState.IsValid)
        {
            await PopulateCreateOptionsAsync(viewModel);
            return View(viewModel);
        }

        try
        {
            await reservationService.CreateRequestAsync(
                viewModel.ToInput(currentUserContext));
            return RedirectToAction(nameof(Index));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            await PopulateCreateOptionsAsync(viewModel);
            return View(viewModel);
        }
    }

    [HttpGet("Details/{id}")]
    public async Task<IActionResult> Details(int id)
        => View(await reservationService.GetTenantByIdAsync(
            new GetTenantReservationByIdInput(
                id,
                currentUserContext.TenantId!.Value)));

    [HttpPost("Cancel/{id}")]
    [Authorize(Policy = PermissionCatalog.TenantPortal.Reservation.Cancel)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, CancelReservationViewModel viewModel)
    {
        if (!ModelState.IsValid)
            return View(nameof(Details), await reservationService.GetTenantByIdAsync(
                new GetTenantReservationByIdInput(
                    id,
                    currentUserContext.TenantId!.Value)));

        await reservationService.CancelTenantAsync(new CancelTenantReservationInput(
            id,
            currentUserContext.TenantId!.Value,
            viewModel.Reason,
            currentUserContext.UserId!));
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("Calendar")]
    public async Task<IActionResult> Calendar([FromQuery] ReservationCalendarQueryViewModel query)
    {
        var tenantId = currentUserContext.TenantId!.Value;
        return View(await reservationService.GetTenantCalendarAsync(
            query.ToTenantInput(tenantId)));
    }

    [HttpGet("Availability")]
    public async Task<IActionResult> Availability([FromQuery] ReservationAvailabilityQueryViewModel query)
    {
        if (!query.TryMap(out var input))
            return BadRequest(new { code = "RESERVATION_AVAILABILITY_INPUT_REQUIRED", message = "Alan, başlangıç ve bitiş zamanı zorunludur." });

        return Json(await reservationService.CheckAvailabilityAsync(input!));
    }

    private async Task PopulateCreateOptionsAsync(TenantReservationCreateViewModel viewModel)
    {
        var options = await reservationService.GetFormOptionsAsync();
        viewModel.Spaces = options.Spaces;
    }
}
