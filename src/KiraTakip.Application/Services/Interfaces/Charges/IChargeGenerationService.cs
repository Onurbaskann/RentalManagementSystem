using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;

namespace KiraTakip.Services.Interfaces.Charges;

public interface IChargeGenerationService
{
    Task GenerateForLeaseAsync(GenerateLeaseChargesInput input);
    Task RegenerateAsync(RegenerateLeaseChargesInput input);
    // I: çağıran sözleşmeyi yetkilendirmiştir. Dönemin tahakkuku ödenmiş/korunmuşsa güncel bedelle fark kadar Manual tahakkuk açar; aynı açıklama+dönem tekrar açılmaz.
    Task OpenRateDifferenceAsync(OpenRateDifferenceInput input);
    // I: kapsam çağıranda (LeaseService). Kilit almaz; yalnız okur.
    Task<RegenerationPreviewDto> GetRegenerationPreviewAsync(GetRegenerationPreviewInput input);
    // Fesih dönemi kıstla yeniden kesilir; ödemesi, bekleyen kartı veya fark borcu olan dönem aynen kalır. Dokunulmayanlar döner.
    Task<IReadOnlyList<RetainedChargeDto>> CancelFutureChargesAsync(CancelFutureLeaseChargesInput input);
    Task RecalculatePendingDueDatesAsync(RecalculateLeaseDueDatesInput input);
    // K: dış giriş (LeaseService.GetDefaultLineItemsAsync). Alan reader kapsamında olmalı.
    Task<IList<ChargeLineItemPreview>> ComposeLineItemsAsync(ComposeLeaseLineItemsInput input);
    // I: çağıran alanı/sözleşmeyi yetkilendirmiştir (LeaseApplicationRules, GenerateForLeaseAsync). Reader okumaz.
    Task<IList<ChargeLineItemPreview>> ComposeLineItemsCoreAsync(ComposeLeaseLineItemsInput input);
}
