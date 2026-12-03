using KiraTakip.Infrastructure.Validation;
using KiraTakip.Domain.Documents;
using KiraTakip.Domain.Payments;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class TenantChargePaymentFormViewModelValidator
    : IValidator<TenantChargePaymentFormViewModel>
{
    public ValidationResult Validate(TenantChargePaymentFormViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.ChargeId <= 0)
            errors.Add(new ValidationError(
                "Tahakkuk seçilmelidir.",
                nameof(input.ChargeId)));
        if (!PaymentInputRules.IsLineItemSelected(input.ChargeLineItemId))
            errors.Add(new ValidationError(
                "Ödeme yapılacak tahakkuk kalemi seçilmelidir.",
                nameof(input.ChargeLineItemId)));
        if (!PaymentInputRules.IsAmountAtLeastMin(input.Amount))
            errors.Add(new ValidationError($"Tutar en az {PaymentInputRules.AmountMin.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))} olmalıdır.", nameof(input.Amount)));
        else if (!PaymentInputRules.HasValidAmountDecimals(input.Amount))
            errors.Add(new ValidationError(
                $"Tutar en fazla {PaymentInputRules.AmountDecimals} ondalık basamak içerebilir.",
                nameof(input.Amount)));
        if (!PaymentInputRules.IsPaymentDateProvided(input.PaymentDate))
            errors.Add(new ValidationError(
                "Ödeme tarihi zorunludur.",
                nameof(input.PaymentDate)));
        if (!PaymentInputRules.IsValidChannel(input.PaymentChannel))
            errors.Add(new ValidationError(
                "Geçerli bir ödeme kanalı seçilmelidir.",
                nameof(input.PaymentChannel)));

        if (input.Receipt == null || input.Receipt.Length == 0)
        {
            errors.Add(new ValidationError(
                "Dekont yüklemeniz zorunludur.",
                nameof(input.Receipt)));
        }
        else
        {
            if (!DocumentInputRules.IsValidFileName(input.Receipt.FileName))
                errors.Add(new ValidationError(
                    $"Dosya adı en fazla {DocumentInputRules.FileNameMaxLength} karakter olabilir.",
                    nameof(input.Receipt)));
            if (!DocumentInputRules.IsValidMimeType(input.Receipt.ContentType))
                errors.Add(new ValidationError(
                    $"Dosya içerik türü en fazla {DocumentInputRules.MimeTypeMaxLength} karakter olabilir.",
                    nameof(input.Receipt)));
        }

        return errors.Count == 0
            ? ValidationResult.Valid()
            : ValidationResult.Invalid(errors);
    }
}
