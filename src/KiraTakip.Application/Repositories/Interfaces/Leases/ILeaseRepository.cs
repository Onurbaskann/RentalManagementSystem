using KiraTakip.Domain.Leases;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Common;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Document;

namespace KiraTakip.Repositories.Interfaces.Leases;

public interface ILeaseRepository : IRepositoryBase<Lease>
{
    Task<bool> AnyMonthlyAsync(CancellationToken cancellationToken = default);
    Task<List<LeaseListItemDto>> GetListAsync(string? filter, SpaceAccessScope scope, bool anchoredMonthly);
    Task<PagedResult<LeaseListItemDto>> GetPagedListAsync(
        TableQuery query,
        string? filter,
        SpaceAccessScope scope,
        bool anchoredMonthly);
    Task<LeaseDetailDto?> GetDetailsAsync(int id, SpaceAccessScope scope);
    Task<LeaseDetailDto?> GetTenantDetailsAsync(int leaseId, int tenantId, SpaceAccessScope scope);
    Task<PagedResult<LeaseListItemDto>> GetTenantPortalPagedListAsync(
        int tenantId,
        TableQuery query,
        SpaceAccessScope scope);
    Task<List<LeaseListItemDto>> GetByTenantIdAsync(int tenantId, SpaceAccessScope scope);
    /// <summary>Verilen alanlardan birinde satırı olan sözleşmeler (excludeLeaseId hariç, tüm durumlar); yalnız TÜM alanları kapsamda olanlar (K32).</summary>
    Task<List<LeaseListItemDto>> GetBySpaceIdsAsync(IReadOnlyCollection<int> spaceIds, int excludeLeaseId, SpaceAccessScope scope);

    /// <summary>Alan yolunun kendisi ya da altındaki alanlarda satırı olan sözleşmeler (tüm durumlar); yalnız TÜM alanları kapsamda olanlar (K32). AreaCount dolu, MonthlyAmount 0.</summary>
    Task<PagedResult<LeaseListItemDto>> GetSubtreePagedListAsync(string spacePath, TableQuery query, SpaceAccessScope scope);
    Task<int> CountSubtreeAsync(string spacePath, SpaceAccessScope scope);

    /// <summary>Verilen alanlarda bugün doluluk tutma aralığı (SpaceOccupancyPolicy.LeaseHoldRange) kapsayan sözleşmelerin kiracı satırları; yalnız kapsamdaki alanlar. Alanın kendi sözleşmesi yoksa en yakın atanın sözleşmesi döner (SpaceId her zaman istenen alandır). IsVisible: sözleşmenin tüm alanları kapsamda (K32). Görünmeyen satırda sözleşme/kiracı Id'si 0, ad boş, grup Id'si null, durum ve tarihler varsayılandır; gizlilik repository sınırında başlar.</summary>
    Task<List<SpaceActiveTenantRow>> GetActiveTenantRowsAsync(IReadOnlyCollection<int> spaceIds, SpaceAccessScope scope);
    Task<int> CountActiveByTenantAsync(int tenantId, DateTime currentTime, SpaceAccessScope scope);
    Task<int> GetTerminatedCountAsync(SpaceAccessScope scope);
    /// <summary>Aktif, TÜFE işaretli, sıradaki yıldönümü bugün veya öncesi olan ve sözleşme süresi içinde kalan sözleşmeler (kapsamdaki). Sıradaki yıldönümü = başlangıç + (günlükteki TÜFE artışı sayısı + 1) yıl.</summary>
    Task<List<PendingTufeIncreaseDto>> GetPendingTufeIncreasesAsync(DateTime today, SpaceAccessScope scope, bool anchoredMonthly);
    Task<int> CountPendingTufeIncreasesAsync(DateTime today, SpaceAccessScope scope, bool anchoredMonthly);

    // Dropdown — entity döner (Tenant + Areas.Space yüklü)
    Task<List<Lease>> GetAktiflerAsync();

    // Dropdown — DTO döner (Manuel Borç ekleme ekranı)
    Task<List<LeaseDropdownDto>> GetActiveDropdownAsync(SpaceAccessScope scope);

    // Tarife çözümü için projeksiyon: sözleşmenin (tek) alanı + yolu + kiracı kategorisi.
    Task<(int SpaceId, string SpacePath, int TenantCategoryId)?> GetSpaceAndCategoryAsync(int leaseId);
    // Toplu (bulk) hali — GetSpaceAndCategoryAsync ile aynı, IN(...) ile genişletilmiş.
    Task<Dictionary<int, (int SpaceId, string SpacePath, int TenantCategoryId)>> GetSpaceAndCategoriesAsync(
        IReadOnlyCollection<int> leaseIds);

    /// <summary>Kiracının aktif sözleşmelerindeki alanlar; ad alanı = sözleşmedeki anlık yol.</summary>
    Task<List<LeaseSpaceOptionDto>> GetActiveLeaseSpacesByTenantIdAsync(
        int tenantId,
        SpaceAccessScope scope,
        CancellationToken ct = default);

    /// <summary>Kiracının aktif sözleşme alanlarından yalnız kapsamdaki (kendisi ya da alt alanı) olanlar; kullanıcı atama listesi.</summary>
    Task<List<LeaseSpaceOptionDto>> GetActiveLeaseSpacesInScopeAsync(
        int tenantId,
        SpaceAccessScope scope,
        CancellationToken ct = default);

    /// <summary>Kiracının, çağıranın görebildiği (tüm alanları kapsamda) birden çok alanlı sözleşmeleri; kısmi kapsam uyarısı kaynağı.</summary>
    Task<List<TenantLeaseAreaPathsDto>> GetTenantLeaseCoverageAsync(int tenantId, SpaceAccessScope scope);

    /// <summary>Kiracı, kapsamdaki alanlarda en az bir sözleşmeye sahipse true. Global kapsamda kiracı varsa true.</summary>
    Task<bool> IsTenantInScopeAsync(int tenantId, SpaceAccessScope scope);

    Task<LeaseSpaceContextDto?> GetSpaceContextAsync(int spaceId);

    /// <summary>Ağaç seçicinin başlangıç düğümleri: kapsamdaki aktif alanlardan, kapsamdaki başka bir alanın altında kalmayanlar (global kapsamda kökler).</summary>
    Task<IReadOnlyList<LeaseSpaceRootDto>> GetSpaceTreeRootsAsync(SpaceAccessScope scope);

    /// <summary>
    /// Kök alan ve aktif torunları (ad yolu dahil). Kök yoksa, pasifse ya da kapsam dışıysa boş liste döner.
    /// Kapsam kökü seçilen alanın üstündeyse ya da eşitse alt ağacın tamamı kapsamdadır.
    /// </summary>
    Task<IReadOnlyList<LeaseSpaceTreeRow>> GetSpaceTreeRowsAsync(int rootId, SpaceAccessScope scope);

    /// <summary>Verilen alanların seçici gösterimi (kapsamdakiler; ad yolu ve m²).</summary>
    Task<List<LeaseSpaceOptionDto>> GetSpaceOptionsByIdsAsync(IReadOnlyCollection<int> ids, SpaceAccessScope scope);

    /// <summary>
    /// Silinmemiş sözleşmelerin alan satırları: alanı verilen yolların kendisi, atası ya da torunu olan ve tutma aralığı
    /// (SpaceOccupancyPolicy.LeaseHoldRange) [from,to] ile kesişenler. Kapsam süzgeci yoktur (doluluk iç sorgusu).
    /// </summary>
    Task<IReadOnlyList<OccupancyRecord>> GetLeaseOccupancyAsync(
        IReadOnlyCollection<string> paths,
        DateTime from,
        DateTime to);

    /// <summary>Kapsamdaki sözleşmenin alanlarının güncel yolları (kök kilidi için); AsNoTracking.</summary>
    Task<IReadOnlyList<string>> GetSpacePathsByLeaseAsync(int leaseId, SpaceAccessScope scope);

    /// <summary>Grubun silinmemiş üye sözleşmeleri (Id, kiracı, durum); kilit sonrası doğrulama için, AsNoTracking.</summary>
    Task<IReadOnlyList<(int LeaseId, int TenantId, LeaseStatus Status)>> GetGroupMembersAsync(int groupId);

    /// <summary>Grubun DB'deki güncel RowVersion'ı; kilit sonrası yeniden doğrulama için, AsNoTracking, kapsamsız. Silinmişse null.</summary>
    Task<byte[]?> GetGroupRowVersionAsync(int groupId);

    /// <summary>Sözleşmenin DB'deki güncel durumu ve RowVersion'ı; kilit sonrası yeniden doğrulama için, AsNoTracking. Silinmişse null.</summary>
    Task<(LeaseStatus Status, byte[] RowVersion)?> GetDecisionStateAsync(int leaseId);

    /// <summary>Grup satırını günceller (UpdatedAt); RowVersion değişir. Üye tek başına değiştiğinde çağrılır.</summary>
    Task TouchGroupAsync(int groupId);

    /// <summary>Kapsamdaki grubun sözleşmelerinin alanlarının güncel yolları (kök kilidi için); AsNoTracking.</summary>
    Task<IReadOnlyList<string>> GetSpacePathsByGroupAsync(int groupId, SpaceAccessScope scope);
    Task<LeaseDraftEditDto?> GetDraftForEditAsync(int leaseId, SpaceAccessScope scope);
    /// <summary>İzlenen taslak; alan satırları (Areas) yüklü. Kapsam dışıysa null.</summary>
    Task<Lease?> GetForDecisionAsync(int leaseId, SpaceAccessScope scope);
    // Kapsamsız iç okuma (tracked): çağıran yetkilendirmiştir.
    Task<Lease?> GetWithAreasAsync(int leaseId);
    Task<bool> HasOpenApplicationForSpaceAsync(
        int spaceId,
        int? excludedLeaseId = null,
        int? excludedLeaseGroupId = null);
    Task<bool> HasChargesAsync(int leaseId);
    /// <summary>İptal edilmemiş ve Paid olmayan tahakkuk var mı.</summary>
    Task<bool> HasUnsettledChargesAsync(int leaseId);
    Task<bool> HasCreationActivityAsync(int leaseId);
    Task<Lease?> GetDeletedApplicationForAuditAsync(int leaseId);
    /// <summary>İşlem günlüğü ve alan satırları (Areas.Space) yüklü.</summary>
    Task<Lease?> GetWithActivityLogAsync(int leaseId);
    Task<List<int>> GetExpiredActiveLeaseIdsAsync(DateTime today, int batchSize);
    Task<Lease?> GetForExpirationAsync(int leaseId);
    Task<LeaseOwnerContextDto?> GetDocumentOwnerContextAsync(int leaseId, bool tenantPortalOnly = false);
    /// <summary>Yalnız Taslak / Revizyon İstendi durumundaki sözleşme; değilse null. Kapsam süzgeci yoktur (DocumentService kontrol eder).</summary>
    Task<LeaseDraftUploadContextDto?> GetDraftUploadContextAsync(int leaseId);
    /// <summary>Tarife çözümü için filtresiz iç sorgu: (SpaceId, TenantId) — ilk alan satırı. Kapsam okunmaz (I).</summary>
    Task<LeasePricingIdentityDto?> GetPricingIdentityAsync(int leaseId);
    Task<List<string>> GetExistingLeaseNosAsync();
    // Dondurulmuş tarifeden aylık tutar hesabı için alan m², kiralanan alan ve sözleşme başlangıcı; tek sorgu.
    Task<List<FrozenAreaPricingInfo>> GetAreaPricingInfosAsync(IReadOnlyCollection<int> leaseIds);

    /// <summary>
    /// Sözleşmenin alan satırlarını verilen listeyle eşitler: yeni alan eklenir, aynı alan güncellenir,
    /// listede olmayan satır silinir. Anlık alanlar alanın o anki değerlerinden yazılır.
    /// </summary>
    Task ReplaceLeaseAreasAsync(
        int leaseId,
        IReadOnlyCollection<(LeaseSpaceContextDto Space, decimal RentedArea)> areas);
}
