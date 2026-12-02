using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;

namespace KiraTakip.Services.Interfaces.Charges;

public interface IChargeGenerationService
{
    Task GenerateForLeaseAsync(GenerateLeaseChargesInput input);
    Task RegenerateAsync(RegenerateLeaseChargesInput input);
    // I: kapsam çağıranda (LeaseService). Kilit almaz; yalnız okur.
    Task<RegenerationPreviewDto> GetRegenerationPreviewAsync(
        int leaseId, DateTime startDate, IReadOnlyCollection<LeaseRateFreezeDecision>? rateDecisions);
    // Ödemesi/bekleyen kartı olan ay iptal edilmez; iptal edilmeyenler döner.
    Task<IReadOnlyList<RetainedChargeDto>> CancelFutureChargesAsync(CancelFutureLeaseChargesInput input);
    Task RecalculatePendingDueDatesAsync(RecalculateLeaseDueDatesInput input);
    // K: dış giriş (LeaseService.GetDefaultLineItemsAsync). Alan reader kapsamında olmalı.
    Task<IList<ChargeLineItemPreview>> ComposeLineItemsAsync(ComposeLeaseLineItemsInput input);
    // I: çağıran alanı/sözleşmeyi yetkilendirmiştir (LeaseApplicationRules, GenerateForLeaseAsync). Reader okumaz.
    Task<IList<ChargeLineItemPreview>> ComposeLineItemsCoreAsync(ComposeLeaseLineItemsInput input);
}
