using KiraTakip.Domain.Payments;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Models.Constants;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class StoreAccountFormViewModelValidator : IValidator<StoreAccountFormViewModel>
{
    public ValidationResult Validate(StoreAccountFormViewModel input)
    {
        var errors = new List<ValidationError>();

        if (!PaymentProviderCodes.Supported.Contains(input.ProviderCode, StringComparer.OrdinalIgnoreCase))
            errors.Add(new ValidationError("Desteklenmeyen ödeme sağlayıcısı.", nameof(input.ProviderCode)));

        if (!CurrencyCodes.Supported.Contains(input.Currency, StringComparer.OrdinalIgnoreCase))
            errors.Add(new ValidationError("Desteklenmeyen para birimi.", nameof(input.Currency)));

        Validate(
            StoreInputRules.IsMerchantIdProvided(input.MerchantId),
            StoreInputRules.IsMerchantIdWithinLimit(input.MerchantId),
            StoreInputRules.MerchantIdMaxLength,
            nameof(input.MerchantId),
            "Merchant ID",
            errors);
        Validate(
            StoreInputRules.IsMerchantUserProvided(input.MerchantUser),
            StoreInputRules.IsMerchantUserWithinLimit(input.MerchantUser),
            StoreInputRules.MerchantUserMaxLength,
            nameof(input.MerchantUser),
            "Merchant kullanıcı",
            errors);
        Validate(
            StoreInputRules.IsMerchantPasswordProvided(input.MerchantPassword),
            StoreInputRules.IsMerchantPasswordWithinLimit(input.MerchantPassword),
            StoreInputRules.MerchantPasswordMaxLength,
            nameof(input.MerchantPassword),
            "Merchant parola",
            errors);

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }

    private static void Validate(
        bool provided,
        bool withinLimit,
        int maxLength,
        string field,
        string label,
        ICollection<ValidationError> errors)
    {
        if (!provided)
            errors.Add(new ValidationError($"{label} zorunludur.", field));
        else if (!withinLimit)
            errors.Add(new ValidationError($"{label} en fazla {maxLength} karakter olabilir.", field));
    }
}
