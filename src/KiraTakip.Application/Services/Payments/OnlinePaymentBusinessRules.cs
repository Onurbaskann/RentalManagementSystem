using KiraTakip.Domain.Payments;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Models.Dtos.Payment;

namespace KiraTakip.Services.Payments;

public class OnlinePaymentBusinessRules : IOnlinePaymentBusinessRules
{
    public void EnsureAmountWithinAvailable(ChargeLineItemPaymentBalanceDto balance, decimal amount)
    {
        Guard.InvalidField(
            !PaymentInputRules.IsAmountAtLeastMin(amount),
            "Amount",
            PaymentInputRules.AmountMinMessage,
            "ONLINE_PAYMENT_AMOUNT_NOT_POSITIVE");
        Guard.InvalidField(
            !PaymentInputRules.HasValidAmountDecimals(amount),
            "Amount",
            PaymentInputRules.AmountDecimalsMessage,
            "ONLINE_PAYMENT_AMOUNT_TOO_MANY_DECIMALS");
        Guard.InvalidField(
            !PaymentAmountPolicy.DoesNotExceedAvailable(amount, balance.AvailableAmount),
            "Amount",
            $"Tutar, kalemin kullanılabilir kalan tutarından ({balance.AvailableAmount:N2} ₺) küçük veya eşit olmalıdır.",
            "ONLINE_PAYMENT_AMOUNT_EXCEEDS_LINE_ITEM_AVAILABLE");
    }

    public bool IsValidStatusTransition(OnlinePaymentTransactionStatus from, OnlinePaymentTransactionStatus to)
        => OnlinePaymentStatusTransitionPolicy.CanTransition(from, to);

    public void EnsureValidStatusTransition(OnlinePaymentTransactionStatus from, OnlinePaymentTransactionStatus to)
    {
        Guard.Conflict(
            !IsValidStatusTransition(from, to),
            $"Sanal POS işlemi '{from}' durumundan '{to}' durumuna geçemez.",
            "ONLINE_PAYMENT_INVALID_STATUS_TRANSITION");
    }

    public OnlinePaymentTransactionStatus NormalizeProviderStatus(string? responseCode, string? transactionStatus)
    {
        if (string.IsNullOrWhiteSpace(transactionStatus))
            return OnlinePaymentTransactionStatus.Unknown;

        return transactionStatus.Trim().ToUpperInvariant() switch
        {
            "AP" => OnlinePaymentTransactionStatus.Approved,
            "FA" or "CA" => OnlinePaymentTransactionStatus.Failed,
            "VD" => OnlinePaymentTransactionStatus.Cancelled,
            "IP" => OnlinePaymentTransactionStatus.Pending,
            _ => OnlinePaymentTransactionStatus.Unknown
        };
    }
}
