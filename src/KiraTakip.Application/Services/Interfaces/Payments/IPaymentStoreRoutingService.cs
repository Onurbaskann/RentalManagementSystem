using KiraTakip.Models.Dtos.PaymentStoreRouting;

namespace KiraTakip.Services.Interfaces.Payments;

public interface IPaymentStoreRoutingService
{
    Task<PaymentStoreRoutingIndexDataDto> GetManagementDataAsync(TableQuery query);
    Task UpsertAsync(UpsertPaymentStoreRoutingInput input);
    /// <summary>Pasifleştirilen kaydın borç tipi kimliğini döner.</summary>
    Task<int> DeactivateOverrideAsync(int id);

    /// <summary>Kapsamlı okuma: kayıt yoksa ya da hedef alanı kapsam dışıysa null.</summary>
    Task<int?> GetOverrideChargeTypeIdAsync(int id);
    Task<int?> GetDefaultStoreIdAsync(int chargeTypeId);
    Task<bool> HasUsableDefaultAsync(int chargeTypeId);
}
