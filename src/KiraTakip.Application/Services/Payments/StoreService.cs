using KiraTakip.Domain.Common;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Data;
using KiraTakip.Domain.Payments;
using KiraTakip.Helpers;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Store;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Payments;

namespace KiraTakip.Services.Payments;

public class StoreService(
    IStoreRepository storeRepository,
    IStoreAccountRepository storeAccountRepository,
    IStoreBusinessRules businessRules,
    IStoreAccountCredentialProtector credentialProtector,
    IUnitOfWork unitOfWork,
    IBusinessClock clock,
    IUniqueConstraintViolationDetector uniqueConstraintDetector,
    IOperationalPolicyProvider operationalPolicyProvider) : IStoreService, ITransactionalService
{
    public Task<PagedResult<StoreListItemDto>> GetPagedListAsync(TableQuery query)
        => storeRepository.GetPagedListAsync(query);

    public Task<StoreDetailDto?> GetDetailAsync(GetStoreDetailInput input)
        => storeRepository.GetDetailAsync(input.StoreId);

    public async Task<int> CreateAsync(CreateStoreInput input)
    {
        operationalPolicyProvider.EnsureOnlinePaymentEnabled();
        ValidateStoreInput(input.Name, input.Description);
        var name = input.Name.Trim();
        var code = CodeSlugger.ToRequiredCode(
            name,
            StoreInputRules.CodeMaxLength,
            nameof(input.Name),
            "Store.NameProducesEmptyCode");
        await businessRules.EnsureCodeAvailableAsync(code);

        var store = new Store
        {
            Name = name,
            Code = code,
            Description = NormalizeOptional(input.Description),
            IsActive = input.IsActive
        };

        await storeRepository.AddAsync(store);
        await SaveWithUniqueConflictAsync(FieldRules.NameProducesExistingCodeMessage, "STORE_CODE_EXISTS");
        return store.Id;
    }

    public async Task UpdateAsync(UpdateStoreInput input)
    {
        operationalPolicyProvider.EnsureOnlinePaymentEnabled();
        var store = await businessRules.GetStoreAsync(input.StoreId);
        ValidateStoreInput(input.Name, input.Description);
        var name = input.Name.Trim();
        var code = CodeSlugger.ToRequiredCode(
            name,
            StoreInputRules.CodeMaxLength,
            nameof(input.Name),
            "Store.NameProducesEmptyCode");
        await businessRules.EnsureCodeAvailableAsync(code, input.StoreId);

        store.Name = name;
        store.Code = code;
        store.Description = NormalizeOptional(input.Description);
        store.IsActive = input.IsActive;

        await SaveWithUniqueConflictAsync(FieldRules.NameProducesExistingCodeMessage, "STORE_CODE_EXISTS");
    }

    public async Task<bool> ToggleStatusAsync(ToggleStoreStatusInput input)
    {
        operationalPolicyProvider.EnsureOnlinePaymentEnabled();
        var store = await businessRules.GetStoreAsync(input.StoreId);
        store.IsActive = !store.IsActive;
        await unitOfWork.SaveChangesAsync();
        return store.IsActive;
    }

    public async Task ReplaceAccountAsync(CreateStoreAccountVersionInput input)
    {
        operationalPolicyProvider.EnsureOnlinePaymentEnabled();
        await businessRules.GetStoreAsync(input.StoreId);
        businessRules.EnsureProviderAndCurrencySupported(input.ProviderCode, input.Currency);
        ValidateAccountInput(input);

        var now = clock.Now;
        var activeAccount = await storeAccountRepository.GetActiveByStoreIdAsync(input.StoreId);
        if (activeAccount != null)
        {
            activeAccount.IsActive = false;
            activeAccount.ValidUntil = now;
            await unitOfWork.SaveChangesAsync();
        }

        var providerCode = PaymentProviderCodes.Supported.Single(code =>
            code.Equals(input.ProviderCode, StringComparison.OrdinalIgnoreCase));
        var currency = CurrencyCodes.Supported.Single(code =>
            code.Equals(input.Currency, StringComparison.OrdinalIgnoreCase));

        var account = new StoreAccount
        {
            StoreId = input.StoreId,
            ProviderCode = providerCode,
            Currency = currency,
            MerchantId = input.MerchantId.Trim(),
            MerchantUser = input.MerchantUser.Trim(),
            ProtectedMerchantPassword = credentialProtector.Protect(input.MerchantPassword),
            ValidFrom = now,
            IsActive = true
        };

        await storeAccountRepository.AddAsync(account);
        await SaveWithUniqueConflictAsync(
            "Bu mağazaya aynı anda yalnız bir aktif hesap tanımlanabilir.",
            "STORE_ACTIVE_ACCOUNT_EXISTS");
    }

    public async Task DeactivateAccountAsync(DeactivateStoreAccountInput input)
    {
        operationalPolicyProvider.EnsureOnlinePaymentEnabled();
        var account = await businessRules.GetActiveAccountAsync(input.StoreId, input.AccountId);
        account.IsActive = false;
        account.ValidUntil = clock.Now;
        await unitOfWork.SaveChangesAsync();
    }

    private static void ValidateStoreInput(string? name, string? description)
    {
        Guard.InvalidField(
            !StoreInputRules.IsNameProvided(name),
            "Name",
            "Ad zorunludur.",
            "Store.NameRequired");
        Guard.InvalidField(
            !StoreInputRules.IsNameWithinLimit(name),
            "Name",
            $"Ad en fazla {StoreInputRules.NameMaxLength} karakter olabilir.",
            "Store.NameTooLong");
        Guard.InvalidField(
            !StoreInputRules.IsDescriptionWithinLimit(description),
            "Description",
            $"Açıklama en fazla {StoreInputRules.DescriptionMaxLength} karakter olabilir.",
            "Store.DescriptionTooLong");
    }

    private static void ValidateAccountInput(CreateStoreAccountVersionInput input)
    {
        Guard.InvalidField(
            !StoreInputRules.IsMerchantIdProvided(input.MerchantId),
            nameof(input.MerchantId),
            "Merchant ID zorunludur.",
            "StoreAccount.MerchantIdRequired");
        Guard.InvalidField(
            !StoreInputRules.IsMerchantIdWithinLimit(input.MerchantId),
            nameof(input.MerchantId),
            $"Merchant ID en fazla {StoreInputRules.MerchantIdMaxLength} karakter olabilir.",
            "StoreAccount.MerchantIdTooLong");
        Guard.InvalidField(
            !StoreInputRules.IsMerchantUserProvided(input.MerchantUser),
            nameof(input.MerchantUser),
            "Merchant kullanıcı zorunludur.",
            "StoreAccount.MerchantUserRequired");
        Guard.InvalidField(
            !StoreInputRules.IsMerchantUserWithinLimit(input.MerchantUser),
            nameof(input.MerchantUser),
            $"Merchant kullanıcı en fazla {StoreInputRules.MerchantUserMaxLength} karakter olabilir.",
            "StoreAccount.MerchantUserTooLong");
        Guard.InvalidField(
            !StoreInputRules.IsMerchantPasswordProvided(input.MerchantPassword),
            nameof(input.MerchantPassword),
            "Merchant parola zorunludur.",
            "StoreAccount.MerchantPasswordRequired");
        Guard.InvalidField(
            !StoreInputRules.IsMerchantPasswordWithinLimit(input.MerchantPassword),
            nameof(input.MerchantPassword),
            $"Merchant parola en fazla {StoreInputRules.MerchantPasswordMaxLength} karakter olabilir.",
            "StoreAccount.MerchantPasswordTooLong");
    }

    private async Task SaveWithUniqueConflictAsync(string message, string code)
    {
        try
        {
            await unitOfWork.SaveChangesAsync();
        }
        catch (Exception exception) when (uniqueConstraintDetector.IsUniqueConstraintViolation(exception))
        {
            throw new BusinessException(message, ErrorType.Conflict, code);
        }
    }

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}
