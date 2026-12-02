using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.PaymentStoreRouting;

namespace KiraTakip.Services.Interfaces.Payments;

public interface IPaymentStoreRoutingBusinessRules : IBusinessRules
{
    Task EnsureUpsertAllowedAsync(UpsertPaymentStoreRoutingInput input);
    Task<PaymentStoreRouting> GetActiveOverrideAsync(int id);

    /// <summary>Kapsamlı okuma: kayıt yoksa ya da hedef alanı aktör kapsamı dışındaysa null; genel kayıt görünür.</summary>
    Task<int?> GetVisibleChargeTypeIdAsync(int id);

    /// <summary>K35: kayıt/pasifleştirme sonrası durumu simüle eder; sözleşme alanlarını ayıracaksa PAYMENT_ROUTING_SPLITS_LEASES. newStoreId null = pasifleştirme.</summary>
    Task EnsureNoLeaseSplitAsync(int chargeTypeId, int? spaceId, int? newStoreId);
}
