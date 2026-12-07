using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Services.Interfaces.Payments;

namespace KiraTakip.Services.Payments;

// Payment.OnlinePaymentEnabled: kapalıyken mağaza, ödeme yönlendirmesi, kartla ödeme ve banka hareketleri kullanılmaz.
public static class OnlinePaymentFeature
{
    public const string DisabledCode = "ONLINE_PAYMENT_DISABLED";
    public const string DisabledMessage = "Sanal POS ve mağaza kullanımı sistem ayarlarında kapalı.";

    public static bool IsOnlinePaymentEnabled(this IOperationalPolicyProvider provider)
        => provider.Current.OnlinePaymentEnabled;

    public static void EnsureOnlinePaymentEnabled(this IOperationalPolicyProvider provider)
        => Guard.Conflict(!provider.IsOnlinePaymentEnabled(), DisabledMessage, DisabledCode);
}
