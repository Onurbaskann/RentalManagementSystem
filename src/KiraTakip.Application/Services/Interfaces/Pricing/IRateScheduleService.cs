using KiraTakip.Models.Dtos.RateSchedule;

namespace KiraTakip.Services.Interfaces.Pricing;

public interface IRateScheduleService
{
    Task<List<RateYearSummaryDto>> GetYearSummariesAsync();
    Task<PagedResult<RateYearSummaryDto>> GetYearSummariesPagedAsync(TableQuery query);
    Task<List<int>> GetExistingYearsAsync();
    Task<RateMatrixDto?> GetMatrixAsync(GetRateMatrixInput input);
    Task SaveMatrixAsync(SaveRateMatrixInput input);
    Task CreateYearAsync(CreateRateYearInput input);
    Task<bool> ToggleStatusAsync(ToggleRateYearStatusInput input);
}
