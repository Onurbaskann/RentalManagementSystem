using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;

namespace KiraTakip.Services.Interfaces.Pricing;

public interface ILeaseRateFreezeService
{
    Task<LeaseRateFreezePlan> BuildPlanByIdAsync(BuildLeaseRateFreezePlanByIdInput input);

    // Lease.Areas yüklü ve (varsa) güncel anlık alanlarıyla verilir; kilitler çağırana aittir.
    Task<LeaseRateFreezePlan> BuildPlanAsync(BuildLeaseRateFreezePlanInput input);

    // Karar kümesi planın eksik kümesiyle uyuşmalı; KIRA için kesilmeme reddedilir. İhlalde BusinessException.
    void ValidateDecisions(LeaseRateFreezePlanDecisionsInput input);

    // K34: ücret kesilecek her borç tipi için alanların çözülen ödeme mağazası tek olmalı. İhlalde BusinessException.
    Task EnsurePaymentStoresAsync(LeaseRateFreezePlanDecisionsInput input);

    Task<IReadOnlyList<string>> GetPaymentStoreMismatchesAsync(LeaseRateFreezePlanDecisionsInput input);

    // K34 uzatma/yeniden üretim: yazılacak satırlar ile mevcut (ileri tarihli dahil) frozen satırların her sınır ayındaki kesilen alan × tip birleşimi mağaza ayrışması mesajları.
    Task<IReadOnlyList<string>> GetStoreMismatchesAsync(GetLeaseRateStoreMismatchesInput input);

    LeaseApprovalSummary CalculateSummary(LeaseRateFreezePlanDecisionsInput input);

    // Kaydetme çağırana aittir. Aynı (alan, tip, EffectiveFrom) satırı güncellenir, yoksa eklenir.
    Task<IReadOnlyList<LeaseRate>> ApplyAsync(LeaseRateFreezePlanDecisionsInput input);

    Task<LeaseApprovalPreviewDto> GetApprovalPreviewAsync(GetLeaseRateApprovalPreviewInput input);

    // Uzatma (K38/K51/K54): alan × borç tipi eski dondurulmuş fiyat (eski bitiş ayı) ve güncel ağaç tarifesi yan yana. Yalnız okur.
    Task<LeaseExtensionPreviewDto> GetExtensionPreviewAsync(GetLeaseRateExtensionPreviewInput input);

    // Karar verilmeyen satıra güncel ağaç tarifesi yazılır; ağaçta yoksa karar zorunludur (K55; KIRA: özel fiyat, kesilmeyecek reddedilir).
    // Özel fiyat kararı için canOverrideRate gerekir. Kaydetme çağırana aittir.
    // Yeniden üretim (K51/K64): aynı plan; yürürlük ayı seçilen ay, eski fiyat o ayda geçerli satırdır, dondurma yılı işlem yılıdır.
    Task<IReadOnlyList<LeaseExtensionRateLineDto>> GetRegenerationRatesAsync(GetLeaseRegenerationRatesInput input);

    Task<IReadOnlyList<LeaseRate>> ApplyRegenerationAsync(ApplyLeaseRateRegenerationInput input);

    Task<IReadOnlyList<LeaseRate>> ApplyExtensionAsync(ApplyLeaseRateExtensionInput input);
}
