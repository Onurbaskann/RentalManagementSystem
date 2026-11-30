using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Models.Dtos.BankTransaction;

namespace KiraTakip.Services.Interfaces.Banking;

public interface IBankTransactionService
{
    Task ImportAsync(ImportBankTransactionsInput input);
    Task<List<StoreRoutingOptionDto>> GetImportStoreOptionsAsync();
    Task<List<BankTransactionListItemDto>> GetAllAsync(GetBankTransactionsInput input);
    Task<PagedResult<BankTransactionListItemDto>> GetPagedAsync(TableQuery query);
    Task<BankTransactionDetailDto?> GetByIdAsync(GetBankTransactionByIdInput input);
    Task<int> GetUnmatchedCountAsync();
    Task MatchAsync(MatchBankTransactionInput input);
    Task<int> UnmatchAsync(UnmatchBankTransactionInput input);
    Task<List<PaymentCandidateDto>> GetPaymentCandidatesAsync(GetBankTransactionPaymentCandidatesInput input);
    Task<List<BankTransactionListItemDto>> GetTransactionCandidatesAsync(GetBankTransactionCandidatesInput input);
}
