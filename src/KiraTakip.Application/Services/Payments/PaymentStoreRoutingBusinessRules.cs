using KiraTakip.Domain.Payments;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Payments;

public class PaymentStoreRoutingBusinessRules(
    IChargeTypeRepository chargeTypeRepository,
    ISpaceRepository spaceRepository,
    IStoreRepository storeRepository,
    IPaymentStoreRoutingRepository routingRepository,
    IPermissionScopeReader scopeReader,
    IBusinessClock clock) : IPaymentStoreRoutingBusinessRules
{
    private const int MaxListedLeases = 10;
    private const string GeneralForbiddenMessage = "Genel yönlendirmeyi yalnız tüm alanlara yetkili kullanıcılar değiştirebilir.";

    public async Task EnsureUpsertAllowedAsync(UpsertPaymentStoreRoutingInput input)
    {
        Guard.NotFound(
            await chargeTypeRepository.GetByIdAsync(input.ChargeTypeId),
            "Borç tipi bulunamadı.",
            "PAYMENT_ROUTING_CHARGE_TYPE_NOT_FOUND");

        ValidateScope(input);
        Guard.Forbidden(
            !input.SpaceId.HasValue && !scopeReader.GlobalAccess,
            GeneralForbiddenMessage,
            PaymentRoutingErrorCodes.GeneralRequiresGlobalAccess);

        if (input.SpaceId.HasValue)
        {
            var found = await spaceRepository.GetNoTrackingAsync(input.SpaceId.Value);
            var space = Guard.NotFound(
                found != null && scopeReader.IsSpaceInScope(found.Path) ? found : null,
                "Alan bulunamadı.",
                "PAYMENT_ROUTING_SPACE_NOT_FOUND");
            Guard.InvalidField(
                !space.IsActive,
                nameof(input.SpaceId),
                "Pasif alan seçilemez.",
                "PAYMENT_ROUTING_SPACE_INACTIVE");
        }

        var store = Guard.NotFound(
            await storeRepository.GetWithAccountsByIdAsync(input.StoreId),
            "Mağaza bulunamadı.",
            "PAYMENT_ROUTING_STORE_NOT_FOUND");
        Guard.InvalidField(
            !store.IsActive,
            nameof(input.StoreId),
            "Yalnız aktif bir mağaza seçilebilir.",
            "PAYMENT_ROUTING_STORE_INACTIVE");

        var activeAccountCount = store.Accounts.Count(account => account.IsActive);
        Guard.InvalidField(
            !StoreAccountPolicy.HasActiveAccount(activeAccountCount),
            nameof(input.StoreId),
            "Seçilen mağazanın aktif hesabı bulunmuyor.",
            "PAYMENT_ROUTING_ACTIVE_ACCOUNT_NOT_FOUND");
        Guard.InvalidField(
            StoreAccountPolicy.HasAccountConflict(activeAccountCount),
            nameof(input.StoreId),
            "Seçilen mağazada birden fazla aktif hesap bulunuyor.",
            "PAYMENT_ROUTING_ACTIVE_ACCOUNT_CONFLICT");
    }

    public async Task<PaymentStoreRouting> GetActiveOverrideAsync(int id)
    {
        var routing = Guard.NotFound(
            await routingRepository.GetTrackedByIdAsync(id),
            "Ödeme yönlendirmesi bulunamadı.",
            "PAYMENT_ROUTING_NOT_FOUND");
        await EnsureManageableAsync(routing);
        Guard.Conflict(
            !routing.IsActive,
            "Ödeme yönlendirmesi zaten pasif.",
            "PAYMENT_ROUTING_ALREADY_INACTIVE");
        Guard.Conflict(
            !PaymentRoutingPolicy.CanDeactivateOverride(routing.SpaceId),
            "Genel mağaza yönlendirmesi pasifleştirilemez; yalnız başka mağazaya güncellenebilir.",
            "PAYMENT_ROUTING_DEFAULT_CANNOT_DEACTIVATE");
        return routing;
    }

    public async Task<int?> GetVisibleChargeTypeIdAsync(int id)
    {
        var routing = await routingRepository.GetTrackedByIdAsync(id);
        if (routing == null) return null;
        if (routing.SpaceId is int spaceId && !await IsSpaceVisibleAsync(spaceId)) return null;
        return routing.ChargeTypeId;
    }

    private async Task EnsureManageableAsync(PaymentStoreRouting routing)
    {
        if (routing.SpaceId is int spaceId)
        {
            if (!await IsSpaceVisibleAsync(spaceId))
                throw new BusinessException(
                    "Ödeme yönlendirmesi bulunamadı.",
                    ErrorType.NotFound,
                    "PAYMENT_ROUTING_NOT_FOUND");
            return;
        }

        Guard.Forbidden(!scopeReader.GlobalAccess, GeneralForbiddenMessage, PaymentRoutingErrorCodes.GeneralRequiresGlobalAccess);
    }

    private async Task<bool> IsSpaceVisibleAsync(int spaceId)
    {
        var space = await spaceRepository.GetNoTrackingAsync(spaceId);
        return space != null && scopeReader.IsSpaceInScope(space.Path);
    }

    public async Task EnsureNoLeaseSplitAsync(int chargeTypeId, int? spaceId, int? newStoreId)
    {
        var entries = await routingRepository.GetActiveEntriesAsync(chargeTypeId);
        var before = entries.Select(entry => new PaymentRoutingRecord(entry.SpacePath, entry.StoreId)).ToList();
        var after = entries
            .Where(entry => entry.SpaceId != spaceId)
            .Select(entry => new PaymentRoutingRecord(entry.SpacePath, entry.StoreId))
            .ToList();
        if (newStoreId.HasValue)
        {
            string? changedPath = null;
            if (spaceId.HasValue)
                changedPath = (await spaceRepository.GetNoTrackingAsync(spaceId.Value))?.Path;
            after.Add(new PaymentRoutingRecord(changedPath, newStoreId.Value));
        }

        var affected = (await routingRepository.GetLeaseScanCandidatesAsync(chargeTypeId, clock.Today))
            .Where(lease => lease.ChargedPathGroups.Any(group =>
                PaymentStoreUniquenessPolicy.ShouldReject(group, before, after)))
            .OrderBy(lease => lease.LeaseNo, StringComparer.Ordinal)
            .ToList();
        if (affected.Count == 0) return;

        var visible = affected.Where(lease => scopeReader.AreAllSpacesInScope(lease.AllAreaPaths)).ToList();
        var hidden = affected.Count - visible.Count;
        var listed = visible.Take(MaxListedLeases)
            .Select(lease => $"{lease.LeaseNo} ({lease.TenantName})")
            .ToList();
        var message = "Bu değişiklik, bir sözleşmenin alanlarını aynı borç tipi için farklı ödeme mağazalarına ayırıyor; "
            + "kayıt yapılamaz.";
        if (listed.Count > 0)
            message += $" Etkilenen sözleşmeler: {string.Join(", ", listed)}";
        if (visible.Count > MaxListedLeases)
            message += $" ve {visible.Count - MaxListedLeases} sözleşme daha";
        if (hidden > 0)
            message += $"{(listed.Count > 0 ? " ve" : " Ayrıca")} kapsamınız dışında {hidden} sözleşme";
        message += ".";

        throw new BusinessValidationException(
            nameof(UpsertPaymentStoreRoutingInput.StoreId),
            message,
            PaymentRoutingErrorCodes.SplitsLeases);
    }

    private static void ValidateScope(UpsertPaymentStoreRoutingInput input)
    {
        Guard.InvalidField(
            !PaymentRoutingPolicy.HasValidScopeSelection(input.SpaceId),
            nameof(input.SpaceId),
            "Geçersiz alan seçimi.",
            "PAYMENT_ROUTING_SCOPE_INVALID");
    }
}
