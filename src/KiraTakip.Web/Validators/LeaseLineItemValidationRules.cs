using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;

namespace KiraTakip.Web.Validators;

internal static class LeaseLineItemValidationRules
{
    public static void AddErrors(
        IReadOnlyList<LeaseLineItemInputDto> lineItems,
        string propertyName,
        ICollection<ValidationError> errors)
    {
        for (var index = 0; index < lineItems.Count; index++)
        {
            var lineItem = lineItems[index];
            var prefix = $"{propertyName}[{index}]";

            if (lineItem.ChargeTypeId <= 0)
                errors.Add(new ValidationError(
                    "Geçerli bir borç tipi seçilmelidir.",
                    $"{prefix}.{nameof(lineItem.ChargeTypeId)}"));
            if (lineItem.CalculationMethod is not (CalculationMethod.Fixed or CalculationMethod.M2))
                errors.Add(new ValidationError(
                    "Geçerli bir hesaplama yöntemi seçilmelidir.",
                    $"{prefix}.{nameof(lineItem.CalculationMethod)}"));
            if (!KiraTakip.Domain.Pricing.RateValueInputRules.IsValidUnitValue(lineItem.UnitValue))
                errors.Add(new ValidationError(
                    KiraTakip.Domain.Pricing.RateValueInputRules.InvalidUnitValueMessage,
                    $"{prefix}.{nameof(lineItem.UnitValue)}"));
            if (lineItem.Amount < 0)
                errors.Add(new ValidationError(
                    "Tutar 0'dan küçük olamaz.",
                    $"{prefix}.{nameof(lineItem.Amount)}"));
            if (lineItem.VatRate is < 0 or > 100)
                errors.Add(new ValidationError(
                    KiraTakip.Domain.Financial.VatPolicy.InvalidRateMessage,
                    $"{prefix}.{nameof(lineItem.VatRate)}"));
        }

        var positiveIds = lineItems.Select(lineItem => lineItem.ChargeTypeId).Where(id => id > 0).ToList();
        if (!LeaseInputRules.HasDuplicateChargeType(positiveIds)) return;
        var seen = new HashSet<int>();
        var duplicateChargeTypeIds = positiveIds.Where(id => !seen.Add(id)).ToHashSet();

        for (var index = 0; index < lineItems.Count; index++)
        {
            if (duplicateChargeTypeIds.Contains(lineItems[index].ChargeTypeId))
                errors.Add(new ValidationError(
                    "Aynı borç tipi birden fazla kez gönderilemez.",
                    $"{propertyName}[{index}].{nameof(LeaseLineItemInputDto.ChargeTypeId)}"));
        }
    }
}
