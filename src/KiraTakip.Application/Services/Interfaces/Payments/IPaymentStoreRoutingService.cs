using KiraTakip.Models.Dtos.PaymentStoreRouting;

namespace KiraTakip.Services.Interfaces.Payments;

public interface IPaymentStoreRoutingService
{
    Task<PaymentStoreRoutingIndexDataDto> GetManagementDataAsync(TableQuery query);
    Task UpsertAsync(UpsertPaymentStoreRoutingInput input);
    /// <summary>Pasifleştirilen kaydın borç tipi kimliğini döner.</summary>
    Task<int> DeactivateOverrideAsync(DeactivatePaymentStoreOverrideInput input);

    /// <summary>Kapsamlı okuma: kayıt yoksa ya da hedef alanı kapsam dışıysa null.</summary>
    Task<int?> GetOverrideChargeTypeIdAsync(GetPaymentStoreOverrideChargeTypeInput input);
    Task<int?> GetDefaultStoreIdAsync(GetDefaultPaymentStoreInput input);
    Task<bool> HasUsableDefaultAsync(CheckUsableDefaultPaymentStoreInput input);
}
