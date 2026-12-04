using KiraTakip.Infrastructure.Hashids;
using KiraTakip.Models.Dtos.RateHierarchy;

namespace KiraTakip.Web.Models.ViewModels;

public static class ParentRateViewModelMapper
{
    public static ParentRateCardViewModel? ToViewModel(this ParentRateCardDto? data)
        => data == null
            ? null
            : new ParentRateCardViewModel
            {
                SourceName = data.SourceName,
                Description = data.Description,
                Rows = data.Rows.Select(row => new ParentRateRowViewModel
                {
                    TenantCategoryHash = row.TenantCategoryId.ToHashId(),
                    ChargeTypeHash = row.ChargeTypeId.ToHashId(),
                    CategoryName = row.CategoryName,
                    ChargeTypeName = row.ChargeTypeName,
                    CalculationMethod = row.CalculationMethod,
                    UnitValue = row.UnitValue,
                    VatRate = row.VatRate,
                    Source = row.Source
                }).ToList()
            };
}
