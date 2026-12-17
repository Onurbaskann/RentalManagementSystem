using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Reservation;

namespace KiraTakip.Web.Models.ViewModels;

public static class ReservationViewModelMapper
{
    public static CalculateReservationInput ToInput(
        this ReservationCalculationQueryViewModel viewModel)
        => new(
            viewModel.SpaceId,
            DateTime.Parse(viewModel.Start!),
            DateTime.Parse(viewModel.End!));

    public static CreateReservationRequestInput ToInput(
        this ReservationCreateViewModel viewModel,
        bool createAndApprove)
        => MapCreate(
            viewModel.SpaceId!.Value,
            viewModel.TenantId!.Value,
            viewModel.StartDate,
            viewModel.EndDate,
            viewModel.Title!,
            viewModel.Description,
            viewModel.Notes,
            viewModel.InternalNotes,
            viewModel.Attendees,
            createAndApprove);

    public static CreateReservationRequestInput ToInput(
        this TenantReservationCreateViewModel viewModel,
        int tenantId)
        => MapCreate(
            viewModel.SpaceId!.Value,
            tenantId,
            viewModel.StartDate,
            viewModel.EndDate,
            viewModel.Title!,
            viewModel.Description,
            viewModel.Notes,
            null,
            viewModel.Attendees,
            false);

    private static CreateReservationRequestInput MapCreate(
        int spaceId,
        int tenantId,
        DateTime startDate,
        DateTime endDate,
        string title,
        string? description,
        string? notes,
        string? internalNotes,
        IReadOnlyList<ReservationAttendeeInputViewModel> attendees,
        bool createAndApprove)
        => new(
            spaceId,
            tenantId,
            startDate,
            endDate,
            title,
            description,
            notes,
            internalNotes,
            attendees
                .Where(attendee => !string.IsNullOrWhiteSpace(attendee.DisplayName)
                    || !string.IsNullOrWhiteSpace(attendee.EmailAddress))
                .Select(attendee => new ReservationAttendeePolicyInput(
                    attendee.DisplayName,
                    attendee.EmailAddress,
                    false))
                .ToList(),
            createAndApprove);

    public static UpdateReservationInput ToInput(
        this ReservationEditViewModel viewModel)
        => new(
            viewModel.Id,
            viewModel.SpaceId!.Value,
            viewModel.TenantId!.Value,
            viewModel.StartDate,
            viewModel.EndDate,
            viewModel.Title!,
            viewModel.Description,
            viewModel.Notes,
            viewModel.InternalNotes,
            viewModel.Attendees
                .Where(attendee => !string.IsNullOrWhiteSpace(attendee.DisplayName)
                    || !string.IsNullOrWhiteSpace(attendee.EmailAddress))
                .Select(attendee => new ReservationAttendeePolicyInput(
                    attendee.DisplayName,
                    attendee.EmailAddress,
                    false))
                .ToList(),
            viewModel.RowVersion,
            viewModel.OverrideReason);
}
