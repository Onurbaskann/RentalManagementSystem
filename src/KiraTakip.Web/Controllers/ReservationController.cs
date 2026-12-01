using KiraTakip.Authorization;
using KiraTakip.Web.Extensions;
using KiraTakip.Web.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Reservations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Models.Dtos.Reservation;

namespace KiraTakip.Web.Controllers;

[Authorize]
[Route("Reservation")]
public class ReservationController(
    IReservationService reservationService,
    ICurrentUserContext currentUserContext,
    ICurrentUserPermissionService permissionService,
    IBusinessClock clock) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = PermissionCatalog.Reservation.Module)]
    public async Task<IActionResult> Index([FromQuery] TableQuery query)
    {
        var reservations = await reservationService.GetPageAsync(query);
        var cancelledCount = await reservationService.GetCancelledCountAsync();

        ViewBag.Query = query;
        ViewBag.CancelledCount = cancelledCount;
        return View(reservations);
    }

    [HttpGet("Calendar")]
    [Authorize(Policy = PermissionCatalog.Reservation.Module)]
    public async Task<IActionResult> Calendar([FromQuery] ReservationCalendarQueryViewModel query)
        => View(await reservationService.GetCalendarAsync(query.ToInternalInput()));

    [HttpGet("Availability")]
    [Authorize(Policy = PermissionCatalog.Reservation.Module)]
    public async Task<IActionResult> Availability([FromQuery] ReservationAvailabilityQueryViewModel query)
    {
        if (!query.TryMap(out var input))
            return BadRequest(new { code = "RESERVATION_AVAILABILITY_INPUT_REQUIRED", message = "Alan, başlangıç ve bitiş zamanı zorunludur." });

        return Json(await reservationService.CheckAvailabilityAsync(input!));
    }

    [HttpGet("Details/{id}")]
    [Authorize(Policy = PermissionCatalog.Reservation.Module)]
    public async Task<IActionResult> Details(int id)
    {
        var reservation = await reservationService.GetByIdAsync(
            new GetReservationByIdInput(id));

        return View(reservation);
    }

    [HttpPost("Approve/{id}")]
    [Authorize(Policy = PermissionCatalog.Reservation.Approve)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id, ApproveReservationViewModel viewModel)
    {
        if (!ModelState.IsValid)
            return View(nameof(Details), await reservationService.GetByIdAsync(
                new GetReservationByIdInput(id)));

        await reservationService.ApproveAsync(new ApproveReservationInput(
            id,
            viewModel.RowVersion,
            currentUserContext.UserId!));
        return RedirectToAction(nameof(Details), new { id = id.ToHashId() });
    }

    [HttpPost("Reject/{id}")]
    [Authorize(Policy = PermissionCatalog.Reservation.Reject)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int id, RejectReservationViewModel viewModel)
    {
        if (!ModelState.IsValid)
            return View(nameof(Details), await reservationService.GetByIdAsync(
                new GetReservationByIdInput(id)));

        await reservationService.RejectAsync(new RejectReservationInput(
            id,
            viewModel.Reason!,
            viewModel.RowVersion,
            currentUserContext.UserId!));
        return RedirectToAction(nameof(Details), new { id = id.ToHashId() });
    }

    [HttpGet("Create")]
    [Authorize(Policy = PermissionCatalog.Reservation.Module)]
    public async Task<IActionResult> Create(ReservationCreateQueryViewModel query)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var viewModel = new ReservationCreateViewModel
        {
            SpaceId = query.SpaceId,
            StartDate = clock.Today.AddDays(1).AddHours(9),
            EndDate = clock.Today.AddDays(1).AddHours(11)
        };
        await PopulateFormOptionsAsync(viewModel);

        return View(viewModel);
    }

    [HttpGet("Edit/{id}")]
    [Authorize(Policy = PermissionCatalog.Reservation.Module)]
    public async Task<IActionResult> Edit(int id)
    {
        var reservation = await reservationService.GetByIdAsync(
            new GetReservationByIdInput(id));
        var viewModel = new ReservationEditViewModel
        {
            Id = reservation.Id,
            SpaceId = reservation.SpaceId,
            TenantId = reservation.TenantId,
            StartDate = reservation.StartDate,
            EndDate = reservation.EndDate,
            Title = reservation.Title,
            Description = reservation.Description,
            Notes = reservation.Notes,
            InternalNotes = reservation.InternalNotes,
            RowVersion = reservation.RowVersion,
            Attendees = reservation.Attendees
                .Where(attendee => !attendee.IsReservationOwner)
                .Select(attendee => new ReservationAttendeeInputViewModel
                {
                    DisplayName = attendee.DisplayName,
                    EmailAddress = attendee.EmailAddress
                })
                .ToList()
        };
        await PopulateEditOptionsAsync(viewModel);
        return View(viewModel);
    }

    [HttpPost("Edit/{id}")]
    [Authorize(Policy = PermissionCatalog.Reservation.Edit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ReservationEditViewModel viewModel)
    {
        viewModel.Id = id;
        if (!ModelState.IsValid)
        {
            await PopulateEditOptionsAsync(viewModel);
            return View(viewModel);
        }

        try
        {
            await reservationService.UpdateAsync(viewModel.ToInput(
                currentUserContext,
                await permissionService.HasPermissionAsync(PermissionCatalog.Reservation.OverrideTimeRestriction)));
            return RedirectToAction(nameof(Details), new { id = id.ToHashId() });
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            await PopulateEditOptionsAsync(viewModel);
            return View(viewModel);
        }
    }

    [HttpPost("Create")]
    [Authorize(Policy = PermissionCatalog.Reservation.Create)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ReservationCreateViewModel viewModel)
    {
        if (!ModelState.IsValid)
        {
            await PopulateFormOptionsAsync(viewModel);

            return View(viewModel);
        }

        try
        {
            var createAndApprove = viewModel.CreateAndApprove
                && await permissionService.HasPermissionAsync(PermissionCatalog.Reservation.Approve);
            await reservationService.CreateRequestAsync(
                viewModel.ToInput(
                    currentUserContext,
                    createAndApprove));

            return RedirectToAction(nameof(Index));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            await PopulateFormOptionsAsync(viewModel);

            return View(viewModel);
        }
    }


    [HttpPost("Cancel/{id}")]
    [Authorize(Policy = PermissionCatalog.Reservation.Cancel)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, CancelReservationViewModel viewModel)
    {
        if (!ModelState.IsValid)
            return RedirectToAction(nameof(Index));

        await reservationService.CancelAsync(new CancelReservationInput(
            id,
            viewModel.Reason,
            await permissionService.HasPermissionAsync(PermissionCatalog.Reservation.OverrideTimeRestriction),
            currentUserContext.UserId));

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("TransferToCharge/{id}")]
    [Authorize(Policy = PermissionCatalog.Reservation.TransferToCharge)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TransferToCharge(int id)
    {
        await reservationService.TransferToChargeAsync(
            new TransferReservationToChargeInput(id));

        return RedirectToAction(nameof(Index));
    }

    // AJAX: ücret önizleme
    [HttpGet("Calculate")]
    [Authorize(Policy = PermissionCatalog.Reservation.Module)]
    public async Task<IActionResult> Calculate(ReservationCalculationQueryViewModel query)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var result = await reservationService.CalculateAsync(query.ToInput());

        return Json(result);
    }

    private async Task PopulateFormOptionsAsync(ReservationCreateViewModel viewModel)
    {
        var options = await reservationService.GetFormOptionsAsync();

        viewModel.Spaces = options.Spaces;
        viewModel.Tenants = options.Tenants;
    }

    private async Task PopulateEditOptionsAsync(ReservationEditViewModel viewModel)
    {
        var options = await reservationService.GetFormOptionsAsync();
        viewModel.Spaces = options.Spaces;
        viewModel.Tenants = options.Tenants;
    }
}
