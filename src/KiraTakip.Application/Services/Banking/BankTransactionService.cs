using KiraTakip.Data;
using KiraTakip.Domain.Banking;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Banking;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Banking;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Payments;
using KiraTakip.Models.Dtos.BankTransaction;

namespace KiraTakip.Services.Banking;

public class BankTransactionService(
    IBankTransactionRepository bankTransactionRepository,
    IPaymentAllocationRepository paymentAllocationRepository,
    IPaymentMatchRepository paymentMatchRepository,
    IEnumerable<IBankaHareketiParser> parsers,
    IOperationalPolicyProvider operationalPolicyProvider,
    IStoreRepository storeRepository,
    IStoreAccountRepository storeAccountRepository,
    IPermissionScopeReader scopeReader,
    IUnitOfWork unitOfWork) : IBankTransactionService, ITransactionalService
{
    // G (S1): içe aktarma izinle global; kapsam okunmaz.
    public async Task ImportAsync(ImportBankTransactionsInput input)
    {
        operationalPolicyProvider.EnsureOnlinePaymentEnabled();
        var parser = parsers.FirstOrDefault(item =>
            item.BankCode.Equals(input.BankCode, StringComparison.OrdinalIgnoreCase));
        Guard.InvalidField(
            parser == null,
            nameof(input.BankCode),
            $"'{input.BankCode}' için parser bulunamadı.");

        var account = Guard.NotFound(
            await storeAccountRepository.GetActiveByStoreIdAsync(input.StoreId, tracking: false),
            "Seçilen mağazanın aktif ödeme hesabı bulunamadı.",
            "BANK_IMPORT_STORE_ACCOUNT_NOT_FOUND");

        var parsed = parser!.Parse(input.File).ToList();
        Guard.InvalidField(
            parsed.Count == 0,
            nameof(input.File),
            "Dosyada içe aktarılabilir banka hareketi bulunamadı.",
            "BANK_IMPORT_NO_TRANSACTIONS");

        EnsureRowsWithinLimits(parsed, nameof(input.File));

        var transactions = parsed.Select(item => item.Transaction).ToList();
        foreach (var transaction in transactions)
            transaction.StoreAccountId = account.Id;

        await bankTransactionRepository.AddRangeAsync(transactions);
        await unitOfWork.SaveChangesAsync();
    }

    private static void EnsureRowsWithinLimits(IReadOnlyList<ParsedBankTransaction> parsed, string field)
    {
        foreach (var (transaction, row) in parsed)
        {
            Guard.InvalidField(
                !BankTransactionInputRules.IsValidDescription(transaction.Description),
                field,
                $"{row}. satır: Açıklama en fazla {BankTransactionInputRules.DescriptionMaxLength} karakter olabilir.",
                "BankTransaction.DescriptionTooLong");
            Guard.InvalidField(
                !BankTransactionInputRules.IsValidSenderIban(transaction.SenderIban),
                field,
                $"{row}. satır: Karşı hesap no en fazla {BankTransactionInputRules.SenderIbanMaxLength} karakter olabilir.",
                "BankTransaction.SenderIbanTooLong");
            Guard.InvalidField(
                !BankTransactionInputRules.IsValidSenderInfo(transaction.SenderInfo),
                field,
                $"{row}. satır: Karşı hesap adı en fazla {BankTransactionInputRules.SenderInfoMaxLength} karakter olabilir.",
                "BankTransaction.SenderInfoTooLong");
        }
    }

    public Task<List<StoreRoutingOptionDto>> GetImportStoreOptionsAsync()
        => storeRepository.GetRoutingOptionsAsync();

    // G + K (S1/D7): eşleşmemiş hareket global; eşleşmiş hareket yalnız eşleştiği ödeme kapsamdaysa görünür.
    // Liste, sayfalama, sayım ve detay repoda aynı predicate'i DB sorgusunda uygular.
    public Task<List<BankTransactionListItemDto>> GetAllAsync(GetBankTransactionsInput input)
        => bankTransactionRepository.GetListAsync(input.Status, scopeReader.SpaceScope);

    public Task<PagedResult<BankTransactionListItemDto>> GetPagedAsync(TableQuery query)
        => bankTransactionRepository.GetPagedListAsync(query, scopeReader.SpaceScope);

    public Task<BankTransactionDetailDto?> GetByIdAsync(GetBankTransactionByIdInput input)
        => bankTransactionRepository.GetDetailAsync(input.Id, scopeReader.SpaceScope);

    // G: eşleşmemiş hareket sayısı kullanıcı kapsamından bağımsızdır; reader okunmaz.
    public Task<int> GetUnmatchedCountAsync()
        => bankTransactionRepository.CountUnmatchedAsync();

    public async Task MatchAsync(MatchBankTransactionInput input)
    {
        operationalPolicyProvider.EnsureOnlinePaymentEnabled();
        var payment = Guard.NotFound(
            await paymentAllocationRepository.GetMatchingContextAsync(input.PaymentId),
            "Ödeme bulunamadı.");

        Guard.Forbidden(
            await IsOutsideScopeAsync(input.PaymentId),
            "Bu ödeme için banka eşleştirmesi yapma yetkiniz bulunmuyor.");

        Guard.Conflict(
            !BankMatchingPolicy.CanMatchPayment(payment.Status),
            "Yalnızca onay bekleyen veya onaylanmış ödemeler banka hareketiyle eşleştirilebilir.");

        Guard.Conflict(
            await paymentMatchRepository.ExistsForPaymentAsync(input.PaymentId),
            "Ödeme başka bir banka hareketiyle zaten eşleştirilmiş.");

        Guard.NotFound(
            await bankTransactionRepository.GetDetailAsync(input.BankTransactionId, scopeReader.SpaceScope),
            "Banka hareketi bulunamadı.");

        var transaction = Guard.NotFound(
            await bankTransactionRepository.GetByIdAsync(input.BankTransactionId),
            "Banka hareketi bulunamadı.");

        Guard.Conflict(
            !BankMatchingPolicy.CanMatchTransaction(transaction.MatchStatus)
                || await paymentMatchRepository.ExistsForBankTransactionAsync(input.BankTransactionId),
            "Banka hareketi başka bir ödemeyle zaten eşleştirilmiş.");

        Guard.Conflict(
            !BankMatchingPolicy.AreStoreAccountsCompatible(payment.StoreAccountId, transaction.StoreAccountId),
            "Banka hareketi ile ödeme farklı mağaza hesaplarına ait olduğu için eşleştirilemez.",
            "BANK_MATCH_STORE_ACCOUNT_MISMATCH");

        var match = new PaymentMatch
        {
            PaymentAllocationId = input.PaymentId,
            BankTransactionId = input.BankTransactionId,
            MatchType = Models.Enums.MatchType.Manual,
        };

        transaction.MatchStatus = BankMatchStatus.ManuallyMatched;

        await paymentMatchRepository.AddAsync(match);
        await unitOfWork.SaveChangesAsync();
    }

    public async Task<int> UnmatchAsync(UnmatchBankTransactionInput input)
    {
        operationalPolicyProvider.EnsureOnlinePaymentEnabled();
        var match = Guard.NotFound(
            await paymentMatchRepository.GetWithDetailsAsync(input.MatchId),
            "Banka eşleşmesi bulunamadı.");

        Guard.Forbidden(
            await IsOutsideScopeAsync(match.PaymentAllocationId),
            "Bu banka eşleşmesini kaldırma yetkiniz bulunmuyor.");

        var paymentId = match.PaymentAllocationId;

        await paymentMatchRepository.RemoveAsync(match);
        match.BankTransaction.MatchStatus = BankMatchStatus.Unmatched;

        await unitOfWork.SaveChangesAsync();

        return paymentId;
    }

    public async Task<List<PaymentCandidateDto>> GetPaymentCandidatesAsync(GetBankTransactionPaymentCandidatesInput input)
    {
        if (await paymentMatchRepository.ExistsForBankTransactionAsync(input.BankTransactionId))
            return [];

        var basis = await bankTransactionRepository.GetMatchingBasisAsync(input.BankTransactionId);
        return basis == null
            ? []
            : await paymentAllocationRepository.GetCandidatesAsync(
                basis,
                GetMatchingPolicy(),
                scopeReader.SpaceScope);
    }

    // K: ödeme kapsam dışıysa (ya da yoksa) NotFound; adaylar eşleşmemiş hareketlerdir (global).
    public async Task<List<BankTransactionListItemDto>> GetTransactionCandidatesAsync(GetBankTransactionCandidatesInput input)
    {
        Guard.NotFound(
            await paymentAllocationRepository.GetDetailsAsync(input.PaymentId, scopeReader.SpaceScope),
            "Ödeme bulunamadı.");

        if (await paymentMatchRepository.ExistsForPaymentAsync(input.PaymentId))
            return [];

        var basis = await paymentAllocationRepository.GetMatchingBasisAsync(input.PaymentId);
        return basis == null
            ? []
            : await bankTransactionRepository.GetTransactionCandidatesAsync(
                basis,
                GetMatchingPolicy());
    }

    private async Task<bool> IsOutsideScopeAsync(int paymentId)
    {
        var scope = scopeReader.SpaceScope;
        if (scope.HasGlobalAccess)
            return false;

        return await paymentAllocationRepository.GetDetailsAsync(paymentId, scope) == null;
    }

    private PaymentMatchingPolicyDto GetMatchingPolicy()
    {
        var policy = operationalPolicyProvider.Current;
        return new PaymentMatchingPolicyDto(
            policy.BankMatchingAmountTolerancePercent,
            policy.BankMatchingDateToleranceDays);
    }
}
