using KiraTakip.Infrastructure.Validation;
using KiraTakip.Domain.Payments;
using KiraTakip.Models;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Web.Validators;

public class CreatePaymentViewModelValidator : IValidator<CreatePaymentViewModel>
{
    public ValidationResult Validate(CreatePaymentViewModel input)
    {
        var errors = new List<ValidationError>();

        if (input.ChargeId <= 0)
            errors.Add(new ValidationError("Tahakkuk seçilmelidir.", nameof(input.ChargeId)));

        if (!PaymentInputRules.IsLineItemSelected(input.ChargeLineItemId))
            errors.Add(new ValidationError(
                "Ödeme yapılacak tahakkuk kalemi seçilmelidir.",
                nameof(input.ChargeLineItemId)));

        if (!PaymentInputRules.IsAmountAtLeastMin(input.Amount))
            errors.Add(new ValidationError(PaymentInputRules.AmountMinMessage, nameof(input.Amount)));
        else if (!PaymentInputRules.HasValidAmountDecimals(input.Amount))
            errors.Add(new ValidationError(
                PaymentInputRules.AmountDecimalsMessage,
                nameof(input.Amount)));

        if (!PaymentInputRules.IsPaymentDateProvided(input.PaymentDate))
            errors.Add(new ValidationError("Ödeme tarihi zorunludur.", nameof(input.PaymentDate)));

        if (!PaymentInputRules.IsValidChannel(input.PaymentChannel))
            errors.Add(new ValidationError("Geçerli bir ödeme kanalı seçilmelidir.", nameof(input.PaymentChannel)));

        return errors.Count == 0 ? ValidationResult.Valid() : ValidationResult.Invalid(errors);
    }
}
