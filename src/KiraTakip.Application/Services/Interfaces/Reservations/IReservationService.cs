using KiraTakip.Models.Dtos;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Reservation;

namespace KiraTakip.Services.Interfaces.Reservations;

public interface IReservationService
{
    Task<List<ReservationListItemDto>> GetAllAsync();
    Task<PagedResult<ReservationListItemDto>> GetPageAsync(TableQuery query);
    Task<int> GetCancelledCountAsync();
    /// <summary>Alanın kendisi ve alt ağacındaki rezervasyonlar (tüm durumlar, sayfalı); hedef alan kapsamda değilse Forbidden, yoksa NotFound.</summary>
    Task<PagedResult<ReservationListItemDto>> GetSpaceReservationsPageAsync(GetSpaceReservationsPageInput input);
    Task<int> GetSpaceReservationCountAsync(GetSpaceReservationCountInput input);
    Task<List<ReservationListItemDto>> GetTenantReservationsAsync(GetTenantReservationsInput input);
    Task<PagedResult<ReservationListItemDto>> GetTenantReservationsPageAsync(GetTenantReservationsPageInput input);
    Task<ReservationListItemDto> GetByIdAsync(GetReservationByIdInput input);
    Task<ReservationListItemDto> GetTenantByIdAsync(GetTenantReservationByIdInput input);
    Task<ReservationCalculationResultDto> CalculateAsync(CalculateReservationInput input);
    Task<int> CreateRequestAsync(CreateReservationRequestInput input);
    Task CancelAsync(CancelReservationInput input);
    Task CancelTenantAsync(CancelTenantReservationInput input);
    Task ApproveAsync(ApproveReservationInput input);
    Task RejectAsync(RejectReservationInput input);
    Task UpdateAsync(UpdateReservationInput input);
    Task<int> TransferToChargeAsync(TransferReservationToChargeInput input);
    Task<ReservationFormOptionsDto> GetFormOptionsAsync();
    Task<ReservationCalendarResultDto> GetCalendarAsync(GetReservationCalendarInput input);
    Task<TenantReservationCalendarResultDto> GetTenantCalendarAsync(
        GetTenantReservationCalendarInput input);
    Task<ReservationAvailabilityResultDto> CheckAvailabilityAsync(
        CheckReservationAvailabilityInput input);

    // Ücret kuralları (alan bazlı)
    Task<List<ReservationSpaceOptionDto>> GetRateRuleSpaceOptionsAsync();
    Task<List<ChargeTypeLookupDto>> GetRateRuleChargeTypeOptionsAsync();
    Task<PagedResult<ReservationRateOverrideListItemDto>> GetRateRulesPagedAsync(TableQuery query);
    Task<ReservationRateOverride?> GetRateRuleByIdAsync(GetRateRuleByIdInput input);
    Task SaveRateRuleAsync(SaveReservationRateRuleInput input);
    Task ToggleRateRuleStatusAsync(ToggleRateRuleStatusInput input);
}
