using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.BankTransaction;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Common;

namespace KiraTakip.Repositories.Interfaces.Banking;

public interface IBankTransactionRepository : IRepositoryBase<BankTransaction>
{
    // Listeleme (DTO)
    // Görünürlük (S1/D7): eşleşmemiş hareket global; eşleşmiş hareket yalnız eşleştiği ödeme kapsamdaysa.
    // Liste, sayfalama ve detay aynı predicate'i DB sorgusunda uygular.
    Task<List<BankTransactionListItemDto>> GetListAsync(BankMatchStatus? status, SpaceAccessScope scope);
    Task<PagedResult<BankTransactionListItemDto>> GetPagedListAsync(TableQuery query, SpaceAccessScope scope);
    Task<BankTransactionDetailDto?> GetDetailAsync(int id, SpaceAccessScope scope);
    Task<int> CountUnmatchedAsync();

    // Eşleştirme adayları (DTO)
    Task<PaymentMatchingBasisDto?> GetMatchingBasisAsync(int bankTransactionId);
    Task<List<BankTransactionListItemDto>> GetTransactionCandidatesAsync(
        PaymentMatchingBasisDto basis,
        PaymentMatchingPolicyDto policy);

    // Eşleştirme yazma işlemleri
    // CSV import için toplu ekleme
    Task AddRangeAsync(IEnumerable<BankTransaction> entities);
}
