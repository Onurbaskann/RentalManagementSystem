using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;

namespace KiraTakip.Services.Interfaces.Leases;

public sealed record ValidatedLeaseApplication(LeaseSpaceContextDto Space, decimal RentedArea);

/// <summary>Başvurunun faturalama koşulları; boşsa aylık, vade kuralı serbest ve TÜFE işareti kapalı sayılır.</summary>
public sealed record LeaseBillingTerms(
    BillingPeriod BillingPeriod,
    DueDateRuleType DueDateRuleType,
    bool IsTufeIncreaseEnabled);

/// <summary>
/// Tekli başvuruda alan başına faturalanan m²: Inputs boşsa kayıtlı değerler korunur;
/// StoredAreas başvuruda zaten kayıtlı alanların RentedArea değeridir (kayıtsız alan için fiziksel alan geçerlidir).
/// </summary>
public sealed record LeaseBilledAreaRequest(
    IReadOnlyList<LeaseSpaceAreaInput>? Inputs,
    bool CanEdit,
    IReadOnlyDictionary<int, decimal> StoredAreas);

/// <summary>Taslak yerleştirme girdisi: alanlar, kiracılar (grupta tüm üyeler), dönem ve kullanıcıya gösterilen kaldırılacak ön tahsis listesi.</summary>
public sealed record LeasePlacementRequest(
    IReadOnlyList<LeaseSpaceContextDto> Spaces,
    IReadOnlyCollection<int> TenantIds,
    DateTime StartDate,
    DateTime EndDate,
    IReadOnlyList<int>? ShownPreAllocationIds,
    bool ConfirmPreAllocationRemoval,
    int? ExcludeLeaseId = null,
    int? ExcludeLeaseGroupId = null,
    bool IsGroupFlow = false,
    IReadOnlyCollection<string>? AdditionalLockPaths = null);

/// <summary>Kilitler altında hesaplanan ön tahsis planı; Now kilitlerden sonra alınan işlem anıdır.</summary>
public sealed record LeasePlacementPlan(
    DateTime Now,
    IReadOnlyList<LeaseSpaceContextDto> Spaces,
    IReadOnlyList<PreAllocation> ToConvert,
    IReadOnlyList<PreAllocation> ToRemove);

/// <summary>Planın yazılacağı sözleşme: kiracının ön tahsisleri bu sözleşmeye dönüşür / bu sözleşme adına kaldırılır.</summary>
public sealed record LeasePlanTarget(int TenantId, int LeaseId, string LeaseNo);

/// <summary>
/// Tekil sözleşme ve paylaşımlı grup akışlarının ortak başvuru/onay kuralları.
/// </summary>
public interface ILeaseApplicationRules
{
    /// <summary>
    /// Kilitsiz doğrulama: alanlar (var, kapsamda, aktif, kiralanabilir, tekrar yok, K52 iç içe yok), kiracı, tarih ve tarife.
    /// isGroupFlow: true = grup tek alan içerir. Alan tekli ya da grup akışında kiralanabilir; akışı kullanıcı seçer.
    /// rentedArea boşsa her alanın kendi m²'si kullanılır (E4). Doluluk bu metotta kontrol edilmez.
    /// </summary>
    Task<IReadOnlyList<ValidatedLeaseApplication>> ValidateApplicationDataAsync(
        IReadOnlyList<int> spaceIds,
        int tenantId,
        DateTime startDate,
        DateTime endDate,
        int dueDay,
        IReadOnlyCollection<LeaseRateOverrideInput> rateOverrides,
        bool isRentFree,
        decimal? rentedArea = null,
        bool isGroupFlow = false,
        LeaseBilledAreaRequest? billedAreas = null,
        LeaseBillingTerms? billingTerms = null);

    /// <summary>
    /// Spec §6.3 adım 3-6: kiracı kilidi, ön tahsis planı, kök kilitleri (Exclusive), liste karşılaştırması,
    /// kapsam (K65) ve onay kontrolü, doluluk ve tek açık başvuru kontrolü. Aktif transaction gerektirir.
    /// </summary>
    Task<LeasePlacementPlan> PlaceAsync(LeasePlacementRequest request);

    /// <summary>Spec §6.3 adım 7: dönüşen ön tahsisler Converted + LeaseId, kaldırılanlar Removed. Etkilenen satır beklenenden azsa hata (geri alma).</summary>
    Task ApplyPreAllocationPlanAsync(
        LeasePlacementPlan plan,
        IReadOnlyCollection<LeasePlanTarget> targets,
        string actorUserId);

    /// <summary>Verilen alan yollarının köklerinde Exclusive kilit alır (onay, uzatma, fesih, silme, grup yolları).</summary>
    Task AcquireRootLocksAsync(IReadOnlyCollection<string> spacePaths);

    /// <summary>Verilen alanlar için [from,to] doluluğu (sözleşme ve aktif ön tahsis) engel bırakmamalı; engelin ayrıntısı verilmez.</summary>
    Task EnsureNoOccupancyAsync(
        IReadOnlyCollection<(int SpaceId, string Path)> spaces,
        DateTime from,
        DateTime to,
        string field,
        int? excludeLeaseId = null,
        int? excludeLeaseGroupId = null,
        DateTime? now = null);

    /// <summary>
    /// Uzatma doğrulamaları (durum, tarih, tüm alanlar hâlâ aktif/kiralanabilir, uzatılan dönemin tüm alanlar için doluluğu, KDV).
    /// Lease.Areas (Space yüklü) dolu olmalıdır. Kök kilitleri, kapsam ve gruplu sözleşme kontrolü çağırana aittir.
    /// </summary>
    Task EnsureExtensionAllowedAsync(
        Lease lease,
        DateTime newEndDate,
        bool isVatApplied,
        decimal vatRate,
        int? excludeLeaseGroupId = null);

    Task<LeaseExtensionPreviewDto> GetExtensionPreviewAsync(Lease lease, DateTime newEndDate);

    Task<IReadOnlyList<LeaseExtensionRateLineDto>> GetRegenerationRatesAsync(Lease lease, DateTime startMonth);

    /// <summary>K34: yeni dönemin kesilen alanları farklı ödeme mağazalarına gidiyorsa mesajlar (önizleme için).</summary>
    Task<IReadOnlyList<string>> GetStoreMismatchesAsync(
        Lease lease, DateTime effectiveFrom, DateTime endDate, IReadOnlyList<LeaseExtensionRateLineDto> lines);

    /// <summary>Fiyat güncellemeli yeniden üretim (K51/K64): startMonth ayından satırlar yazılır; kaydetme çağırana aittir.</summary>
    Task<IReadOnlyList<LeaseRate>> ApplyRegenerationRatesAsync(
        Lease lease,
        DateTime startMonth,
        bool canOverrideRate,
        IReadOnlyList<LeaseRateFreezeDecision> decisions);

    /// <summary>
    /// Uzatma tarifesi (K38/K54): yeni satırlar EffectiveMonthForExtension ayından yazılır; kaydetme çağırana aittir.
    /// Dönen liste yazılan satırlardır.
    /// </summary>
    Task<IReadOnlyList<LeaseRate>> ApplyExtensionRatesAsync(
        Lease lease,
        DateTime newEndDate,
        bool canOverrideRate,
        IReadOnlyList<LeaseRateFreezeDecision> decisions);

    Task EnsureRateOverridesAsync(
        IReadOnlyCollection<LeaseRateOverrideInput> rateOverrides,
        decimal area,
        bool isRentFree = false);

    /// <summary>
    /// Doluluğu yeniden kontrol eder, onay doğrulamalarını çalıştırır, alan satırlarının anlık alanlarını güncel
    /// değerlerinden yeniden yazar, tarifeyi dondurur (K55; eksik satırlar için rateDecisions zorunlu), K34 mağaza
    /// kontrolünü yapar ve sözleşmeyi Active yapar; inceleme geçmişi ve işlem günlüğünü ekler.
    /// Lease.Areas dolu olmalıdır; kök kilitleri çağırana aittir. Kaydetme ve tahakkuk üretimi çağırana aittir.
    /// </summary>
    Task ActivateAsync(
        Lease lease,
        string actorUserId,
        string? explanation,
        IReadOnlyList<LeaseRateFreezeDecision>? rateDecisions = null);

    Task<LeaseApprovalPreviewDto> GetApprovalPreviewAsync(Lease lease);

    Task AddReviewAsync(
        Lease lease,
        LeaseReviewActionType actionType,
        LeaseStatus? fromStatus,
        LeaseStatus? toStatus,
        string actorUserId,
        string? explanation = null);
}
