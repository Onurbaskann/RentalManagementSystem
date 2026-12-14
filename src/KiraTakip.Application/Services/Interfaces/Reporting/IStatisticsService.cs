using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;

namespace KiraTakip.Services.Interfaces.Reporting;

public interface IStatisticsService
{
    bool IsActive(GetLeaseActiveStateInput input);
    Task<decimal> GetMonthlyAmountAsync(GetLeaseMonthlyAmountInput input);
    // Verilen ayın (ayın 1'i alınır) aylık tutarı; dondurulmuş tarifesi olmayan taslakta canlı çözüm.
    Task<decimal> GetMonthlyAmountAsync(GetLeaseMonthlyAmountAtMonthInput input);
    // Toplu hali — bugünkü aylık tutarla aynı hesaplama, çok sayıda sözleşme için N+1
    // sorgu yerine tek seferde bulk-resolve eder (ör. alan detayı). Anahtar: Lease.Id.
    Task<Dictionary<int, decimal>> GetMonthlyAmountsAsync(GetLeaseMonthlyAmountsInput input);
    Task<decimal> GetAnnualAmountAsync(GetLeaseAnnualAmountInput input);
    Task<LeaseSummaryDto> GetLeaseSummaryAsync(GetLeaseSummaryInput input);
    int GetRemainingDays(GetLeaseRemainingDaysInput input);
    double GetDurationPercentage(GetLeaseDurationPercentageInput input);
    decimal CalculateInflationAdjustedAmount(CalculateInflationAdjustedAmountInput input);
    decimal CalculateVatAmount(CalculateVatAmountInput input);
    decimal CalculateVatIncludedAmount(CalculateVatIncludedAmountInput input);
    RentIncreaseCalculationResult CalculateRentIncrease(CalculateRentIncreaseInput input);
}
