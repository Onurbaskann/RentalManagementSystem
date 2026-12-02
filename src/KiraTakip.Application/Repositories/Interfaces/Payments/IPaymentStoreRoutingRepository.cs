using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Repositories.Interfaces.Common;

namespace KiraTakip.Repositories.Interfaces.Payments;

public interface IPaymentStoreRoutingRepository : IRepositoryBase<PaymentStoreRouting>
{
    Task<PagedResult<PaymentStoreRoutingListItemDto>> GetPagedListAsync(TableQuery query, SpaceAccessScope scope);
    Task<int> GetHistoryCountAsync();
    Task<List<MissingDefaultRoutingDto>> GetMissingDefaultsAsync();
    Task<PaymentStoreRouting?> FindActiveAsync(
        int chargeTypeId,
        int? spaceId,
        bool tracking = true);
    Task<PaymentStoreRouting?> GetTrackedByIdAsync(int id);
    Task<int?> GetDefaultStoreIdAsync(int chargeTypeId);
    Task<bool> HasUsableDefaultAsync(int chargeTypeId);
    Task<PaymentRoutingResolutionCandidateDto?> GetResolutionCandidateAsync(
        int chargeTypeId,
        int? spaceId,
        CancellationToken cancellationToken = default);
    Task<bool> HasActiveRoutingForStoreAsync(int storeId);

    /// <summary>K35 simülasyonu: borç tipinin aktif kayıtları (alan yolu ile; genel kayıtta yol null). Kapsam süzgeci yoktur (iç çözüm).</summary>
    Task<List<RoutingEntryDto>> GetActiveEntriesAsync(int chargeTypeId);

    /// <summary>
    /// K35 taranan sözleşmeler: açık (S-16) ya da bu borç tipinde ödenmemiş kalemi olan, en az iki alanlı sözleşmeler;
    /// her biri için bu tipte kesilen alanlar. Kapsam süzgeci yoktur (iç çözüm).
    /// </summary>
    Task<List<RoutingScanLeaseDto>> GetLeaseScanCandidatesAsync(int chargeTypeId, DateTime today);
}
