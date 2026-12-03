using KiraTakip.Domain.Common;
using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Payments;

public static class PaymentInputRules
{
    public const int RejectionReasonMaxLength = 500;
    public const int PosReferenceNoMaxLength = 100;
    public const decimal AmountMin = 0.01m;
    public const int AmountDecimals = 2;
    public const decimal AmountStep = 0.01m;

    public static readonly string AmountMinMessage
        = $"Tutar en az {AmountMin.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))} olmalıdır.";

    public static readonly string AmountDecimalsMessage
        = $"Tutar en fazla {AmountDecimals} ondalık basamak içerebilir.";

    public static bool IsAmountAtLeastMin(decimal amount) => amount >= AmountMin;

    public static bool HasValidAmountDecimals(decimal amount)
        => FieldRules.HasAtMostDecimals(amount, AmountDecimals);

    public static bool IsPaymentDateProvided(DateTime paymentDate) => paymentDate != default;

    public static bool IsValidChannel(PaymentChannel channel) => FieldRules.IsDefinedEnum(channel);

    public static bool IsLineItemSelected(int? chargeLineItemId) => chargeLineItemId is > 0;

    public static bool IsValidPosReferenceNo(string? posReferenceNo)
        => FieldRules.IsWithinMaxLength(posReferenceNo, PosReferenceNoMaxLength);

    public static bool IsValidRejectionReason(string? reason)
        => FieldRules.IsRequired(reason)
            && FieldRules.IsWithinMaxLength(reason, RejectionReasonMaxLength);
}
