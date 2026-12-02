using KiraTakip.Models.Dtos;
using KiraTakip.Repositories.Interfaces.Common;

namespace KiraTakip.Repositories.Interfaces.Pricing;

public interface ILeaseRateRepository : IRepositoryBase<LeaseRate>
{
    Task<RateValueDto?> GetRateAsync(int leaseId, int chargeTypeId);
    // Toplu (bulk) hali — GetRateAsync ile birebir aynı filtre (IsActive kontrolü yok), yalnız IN(...) ile genişletilmiş.
    Task<List<(int LeaseId, int ChargeTypeId, RateValueDto Rate)>> GetRatesAsync(
        IReadOnlyCollection<int> leaseIds, IReadOnlyCollection<int> chargeTypeIds);
    // rates: LeaseId/ChargeTypeId/değer alanları dolu şablonlar; sözleşmenin her alanı için bir satır üretilir.
    // Yalnız dondurulmamış (taslak) satırları değiştirir; dondurulmuş satıra dokunmaz ve onunla çakışan şablonu yazmaz.
    Task ReplaceAsync(int leaseId, int tenantId, DateTime leaseStartDate, IReadOnlyCollection<LeaseRate> rates);
    Task<List<LeaseRate>> GetWithChargeTypeAsync(int leaseId);
    // Takip edilen (tracked) tüm tarife satırları; dondurma yazımı için.
    Task<List<LeaseRate>> GetAllForLeaseAsync(int leaseId);
    // Yalnız dondurulmamış satırları siler.
    Task SoftDeleteByLeaseIdAsync(int leaseId);
    // Tahakkuk üretiminin tek kaynağı: dondurulmuş (FrozenAt dolu) satırlar, izlenmeyen.
    Task<List<LeaseRate>> GetFrozenForLeaseAsync(int leaseId);
    // Gösterilen aylık tutar için toplu okuma: verilen sözleşmelerin dondurulmuş satırları, tek sorgu, izlenmeyen.
    Task<List<LeaseRate>> GetFrozenForLeasesAsync(IReadOnlyCollection<int> leaseIds);
    // Uzatma (K38/K54): şablonlar her alan için effectiveFrom ayından geçerli LeaseSpecific, dondurulmuş satır olarak yazılır; aynı ay satırı güncellenir. Kaydetme çağırana aittir.
    Task UpsertFrozenFromMonthAsync(
        int leaseId, int tenantId, DateTime effectiveFrom, DateTime frozenAt, IReadOnlyCollection<LeaseRate> rates);
}
