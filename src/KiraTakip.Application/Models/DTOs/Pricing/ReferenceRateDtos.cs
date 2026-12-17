using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Pricing;

public sealed record ReferenceRateDto(int Id, ReferenceRateType RateType, int? Year, int? Month, decimal Value);

public sealed record ListReferenceRatesInput(ReferenceRateType? RateType);

public sealed record GetReferenceRateInput(int Id);

public sealed record GetTufeRateInput(int Year, int Month);

public sealed record SaveReferenceRateInput(int? Id, ReferenceRateType RateType, int? Year, int? Month, decimal Value);

public sealed record DeleteReferenceRateInput(int Id);
