using KiraTakip.Domain.Reporting;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Report;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Reporting;

namespace KiraTakip.Services.Reporting;

public class ReportService(
    IChargeRepository chargeRepository,
    IPaymentAllocationRepository paymentAllocationRepository,
    IStoreRepository storeRepository,
    IChargeTypeRepository chargeTypeRepository,
    IPermissionScopeReader scopeReader) : IReportService
{
    // K33: rakamlar kullanıcının alan payıdır (kapsam detay düzeyinde); alan, mağaza ve borç tipi filtre seçenekleri kapsamla sınırlıdır.
    public async Task<MonthlyCollectionReportDto> GetMonthlyCollectionReportAsync(
        GetMonthlyCollectionReportInput input)
    {
        Guard.InvalidField(
            !ReportInputRules.IsValidYear(input.Year),
            "Year",
            $"Yıl {ReportInputRules.YearMin} ile {ReportInputRules.YearMax} arasında olmalıdır.",
            "Report.YearOutOfRange");
        var scope = scopeReader.SpaceScope;
        var report = await chargeRepository.GetMonthlyCollectionReportAsync(input, scope);
        var collectedRows = await paymentAllocationRepository.GetCollectedByMonthAsync(input, scope);
        var collectedByMonth = collectedRows.ToDictionary(row => row.Month);

        var rowsByMonth = report.Rows.ToDictionary(row => row.Month);

        report.Rows = Enumerable.Range(1, 12)
            .Select(month =>
            {
                var row = rowsByMonth.GetValueOrDefault(month)
                    ?? new MonthlyCollectionReportRowDto { Month = month };
                if (collectedByMonth.TryGetValue(month, out var collected))
                {
                    row.CollectedAmount = collected.CollectedAmount;
                    row.CollectedPaymentCount = collected.CollectedPaymentCount;
                }
                return row;
            })
            .ToList();

        if (!report.AvailableYears.Contains(input.Year))
        {
            report.AvailableYears.Add(input.Year);
            report.AvailableYears = report.AvailableYears
                .OrderByDescending(year => year)
                .ToList();
        }

        var stores = await storeRepository.GetAllOptionsAsync();
        var chargeTypes = await chargeTypeRepository.GetListAsync();

        report.Stores = stores;
        report.ChargeTypes = chargeTypes
            .OrderBy(chargeType => chargeType.Name)
            .Select(chargeType => new ReportChargeTypeOptionDto(chargeType.Id, chargeType.Name))
            .ToList();
        report.Spaces = (await chargeRepository.GetReportSpaceOptionsAsync(scope))
            .Select(space => new ReportSpaceOptionDto(space.Id, space.NamePath, space.IsActive))
            .ToList();
        report.SelectedSpaceId = input.SpaceId;
        report.SelectedStoreId = input.StoreId;
        report.SelectedChargeTypeId = input.ChargeTypeId;

        report.OdenenByPaymentYear = await paymentAllocationRepository.GetPaymentYearBreakdownForChargeYearAsync(input, scope);
        report.CashBasisByChargeYear = await paymentAllocationRepository.GetCashBasisByChargeYearAsync(input, scope);

        var priorYearsOverdue = await chargeRepository.GetPriorYearsOverdueAsync(input, scope);
        report.PriorYearsOverdueCount = priorYearsOverdue.OverdueChargeCount;
        report.PriorYearsOverdueAmount = priorYearsOverdue.OverdueAmount;

        return report;
    }
}
