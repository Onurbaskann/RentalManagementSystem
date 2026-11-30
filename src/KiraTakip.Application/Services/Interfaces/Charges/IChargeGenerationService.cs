using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;

namespace KiraTakip.Services.Interfaces.Charges;

public interface IChargeGenerationService
{
    Task GenerateForLeaseAsync(GenerateLeaseChargesInput input);
    Task RegenerateAsync(RegenerateLeaseChargesInput input);
    Task CancelFutureChargesAsync(CancelFutureLeaseChargesInput input);
    Task RecalculatePendingDueDatesAsync(RecalculateLeaseDueDatesInput input);
    // K: dış giriş (LeaseService.GetDefaultLineItemsAsync). Alan reader kapsamında olmalı.
    Task<IList<ChargeLineItemPreview>> ComposeLineItemsAsync(ComposeLeaseLineItemsInput input);
    // I: çağıran alanı/sözleşmeyi yetkilendirmiştir (LeaseApplicationRules, GenerateForLeaseAsync). Reader okumaz.
    Task<IList<ChargeLineItemPreview>> ComposeLineItemsCoreAsync(ComposeLeaseLineItemsInput input);
}
