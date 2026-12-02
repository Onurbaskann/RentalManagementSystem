using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;

namespace KiraTakip.Services.Interfaces.Pricing;

public interface ILeaseRateFreezeService
{
    Task<LeaseRateFreezePlan> BuildPlanAsync(int leaseId, DateTime effectiveFrom, int freezeYear);

    // Lease.Areas yüklü ve (varsa) güncel anlık alanlarıyla verilir; kilitler çağırana aittir.
    Task<LeaseRateFreezePlan> BuildPlanAsync(
        Lease lease, DateTime effectiveFrom, int freezeYear, bool reuseDraftRows = true);

    // Karar kümesi planın eksik kümesiyle uyuşmalı; KIRA için kesilmeme reddedilir. İhlalde BusinessException.
    void ValidateDecisions(LeaseRateFreezePlan plan, IReadOnlyList<LeaseRateFreezeDecision> decisions);

    // K34: ücret kesilecek her borç tipi için alanların çözülen ödeme mağazası tek olmalı. İhlalde BusinessException.
    Task EnsurePaymentStoresAsync(LeaseRateFreezePlan plan, IReadOnlyList<LeaseRateFreezeDecision> decisions);

    Task<IReadOnlyList<string>> GetPaymentStoreMismatchesAsync(
        LeaseRateFreezePlan plan,
        IReadOnlyList<LeaseRateFreezeDecision> decisions);

    // K34 uzatma/yeniden üretim: yazılacak satırlar ile mevcut (ileri tarihli dahil) frozen satırların her sınır ayındaki kesilen alan × tip birleşimi mağaza ayrışması mesajları.
    Task<IReadOnlyList<string>> GetStoreMismatchesAsync(
        Lease lease, DateTime effectiveFrom, DateTime endDate, IReadOnlyList<LeaseExtensionRateLineDto> lines);

    LeaseApprovalSummary CalculateSummary(LeaseRateFreezePlan plan, IReadOnlyList<LeaseRateFreezeDecision> decisions);

    // Kaydetme çağırana aittir. Aynı (alan, tip, EffectiveFrom) satırı güncellenir, yoksa eklenir.
    Task<IReadOnlyList<LeaseRate>> ApplyAsync(LeaseRateFreezePlan plan, IReadOnlyList<LeaseRateFreezeDecision> decisions);

    Task<LeaseApprovalPreviewDto> GetApprovalPreviewAsync(Lease lease);

    // Uzatma (K38/K51/K54): alan × borç tipi eski dondurulmuş fiyat (eski bitiş ayı) ve güncel ağaç tarifesi yan yana. Yalnız okur.
    Task<LeaseExtensionPreviewDto> GetExtensionPreviewAsync(Lease lease, DateTime newEndDate);

    // Karar verilmeyen satıra güncel ağaç tarifesi yazılır; ağaçta yoksa karar zorunludur (K55; KIRA: özel fiyat, kesilmeyecek reddedilir).
    // Özel fiyat kararı için canOverrideRate gerekir. Kaydetme çağırana aittir.
    // Yeniden üretim (K51/K64): aynı plan; yürürlük ayı seçilen ay, eski fiyat o ayda geçerli satırdır, dondurma yılı işlem yılıdır.
    Task<IReadOnlyList<LeaseExtensionRateLineDto>> GetRegenerationRatesAsync(Lease lease, DateTime startMonth);

    Task<IReadOnlyList<LeaseRate>> ApplyRegenerationAsync(
        Lease lease,
        DateTime startMonth,
        IReadOnlyList<LeaseRateFreezeDecision> decisions,
        bool canOverrideRate);

    Task<IReadOnlyList<LeaseRate>> ApplyExtensionAsync(
        Lease lease,
        DateTime newEndDate,
        IReadOnlyList<LeaseRateFreezeDecision> decisions,
        bool canOverrideRate);
}
