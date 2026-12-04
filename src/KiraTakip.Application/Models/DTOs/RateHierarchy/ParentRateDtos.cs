using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.RateHierarchy;

public sealed record ParentRateCardDto(
    string SourceName,
    string? Description,
    IReadOnlyList<ParentRateRowDto> Rows);

public sealed record ParentRateRowDto(
    string CategoryName,
    string ChargeTypeName,
    CalculationMethod CalculationMethod,
    decimal UnitValue,
    decimal VatRate,
    int TenantCategoryId,
    int ChargeTypeId,
    string? Source = null);
