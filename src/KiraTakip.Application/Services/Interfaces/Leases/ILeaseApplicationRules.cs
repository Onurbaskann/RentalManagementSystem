using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;

namespace KiraTakip.Services.Interfaces.Leases;

public sealed record ValidatedLeaseApplication(LeaseSpaceContextDto Space, decimal RentedArea);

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
    /// isGroupFlow: true = tek alan ve paylaşımlı olmalı, false = paylaşımlı alan reddedilir (K27).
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
        bool isGroupFlow = false);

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
    /// Uzatma doğrulamaları (durum, tarih, alan hâlâ aktif/kiralanabilir, uzatılan dönemin doluluğu, tarife, KDV).
    /// Yalnız tek alanlı sözleşme; Lease.Areas (Space yüklü) dolu olmalıdır. Kök kilitleri, kapsam ve gruplu sözleşme kontrolü çağırana aittir.
    /// </summary>
    Task EnsureExtensionAllowedAsync(
        Lease lease,
        DateTime newEndDate,
        bool isVatApplied,
        decimal vatRate,
        bool updateRate,
        bool canOverrideRate,
        IReadOnlyCollection<LeaseRateOverrideInput> rateOverrides,
        int? excludeLeaseGroupId = null);

    Task EnsureRateOverridesAsync(
        IReadOnlyCollection<LeaseRateOverrideInput> rateOverrides,
        decimal area,
        bool isRentFree = false);

    /// <summary>
    /// Çok alanlı sözleşmeyi reddeder (F3'e kadar), doluluğu yeniden kontrol eder, onay doğrulamalarını çalıştırır,
    /// alan satırının anlık alanlarını alanın o anki değerlerinden yeniden yazar ve sözleşmeyi Active yapar;
    /// inceleme geçmişi ve işlem günlüğünü ekler. Lease.Areas dolu olmalıdır; kök kilitleri çağırana aittir.
    /// Kaydetme ve tahakkuk üretimi çağırana aittir.
    /// </summary>
    Task ActivateAsync(
        Lease lease,
        string actorUserId,
        string? explanation);

    Task AddReviewAsync(
        Lease lease,
        LeaseReviewActionType actionType,
        LeaseStatus? fromStatus,
        LeaseStatus? toStatus,
        string actorUserId,
        string? explanation = null);
}
