using KiraTakip.Domain.Financial;
using KiraTakip.Domain.Reservations;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class ReservationRateOverrideViewModelValidator : IValidator<ReservationRateOverrideViewModel>
{
    public ValidationResult Validate(ReservationRateOverrideViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.SpaceId is null or <= 0)
            errors.Add(new ValidationError("Alan seçilmelidir.", nameof(input.SpaceId)));
        if (input.ChargeTypeId is null or <= 0)
            errors.Add(new ValidationError("Borç tipi seçilmelidir.", nameof(input.ChargeTypeId)));
        if (!ReservationInputRules.IsValidFreeDuration(input.FreeDurationMinutes))
            errors.Add(new ValidationError(
                $"Ücretsiz süre {ReservationInputRules.RateFreeDurationMinMinutes}–{ReservationInputRules.RateFreeDurationMaxMinutes} dakika arası olmalıdır.",
                nameof(input.FreeDurationMinutes)));
        if (!ReservationInputRules.IsValidBillingPeriod(input.BillingPeriodMinutes))
            errors.Add(new ValidationError(
                "Periyot süresi 0 olamaz. Lütfen geçerli bir periyot süresi giriniz.",
                nameof(input.BillingPeriodMinutes)));
        if (!ReservationInputRules.IsPeriodRateAtLeastMin(input.PeriodRate))
            errors.Add(new ValidationError(
                "Tutar sıfır veya daha büyük olmalıdır.",
                nameof(input.PeriodRate)));
        else if (!ReservationInputRules.HasValidPeriodRateDecimals(input.PeriodRate))
            errors.Add(new ValidationError(
                $"Tutar en fazla {ReservationInputRules.RatePeriodRateDecimals} ondalık basamak içerebilir.",
                nameof(input.PeriodRate)));
        else if (!ReservationInputRules.IsPeriodRateAtMostMax(input.PeriodRate))
            errors.Add(new ValidationError(
                $"Tutar en fazla {ReservationInputRules.RatePeriodRateMax:N2} olabilir.",
                nameof(input.PeriodRate)));
        if (input.KdvRate is null)
            errors.Add(new ValidationError("KDV oranı zorunludur.", nameof(input.KdvRate)));
        else if (!VatPolicy.IsValidRate(input.KdvRate.Value))
            errors.Add(new ValidationError(
                VatPolicy.InvalidRateMessage,
                nameof(input.KdvRate)));
        if (!ReservationInputRules.IsValidRateRuleDescription(input.Description))
            errors.Add(new ValidationError(
                $"Açıklama en fazla {ReservationInputRules.RateRuleDescriptionMaxLength} karakter olabilir.",
                nameof(input.Description)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
