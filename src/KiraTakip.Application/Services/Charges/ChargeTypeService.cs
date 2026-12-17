using KiraTakip.Domain.Common;
using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Helpers;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.ChargeType;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Payments;
using KiraTakip.Repositories.Interfaces.Reservations;
using KiraTakip.Services.Interfaces.Charges;

namespace KiraTakip.Services.Charges;

public class ChargeTypeService(
    IChargeTypeRepository chargeTypeRepository,
    IReservationRateOverrideRepository reservationRateRepository,
    IPaymentStoreRoutingRepository paymentStoreRoutingRepository,
    IUnitOfWork uow,
    IOperationalPolicyProvider operationalPolicyProvider) : IChargeTypeService
{
    public Task<List<ChargeTypeListItemDto>> GetListAsync() => chargeTypeRepository.GetListAsync();
    public Task<PagedResult<ChargeTypeListItemDto>> GetPagedListAsync(TableQuery query)
        => chargeTypeRepository.GetPagedListAsync(query);

    public async Task<ChargeTypeEditDto?> GetByIdAsync(GetChargeTypeByIdInput input)
    {
        var entity = await chargeTypeRepository.GetByIdAsync(input.ChargeTypeId);
        return entity is null
            ? null
            : new ChargeTypeEditDto(entity.Id, entity.Name, entity.Behavior, entity.SortOrder, entity.IsActive, entity.IsSystem);
    }

    public async Task<int> GetNextSortOrderAsync() => (await chargeTypeRepository.GetMaxSortOrderAsync()) + 1;

    public async Task<int> CreateAsync(CreateInput input)
    {
        ValidateInput(input.Name, input.SortOrder);
        var code = CodeSlugger.ToRequiredCode(
            input.Name,
            ChargeTypeInputRules.CodeMaxLength,
            nameof(input.Name),
            "ChargeType.NameProducesEmptyCode");
        Guard.InvalidField(
            await chargeTypeRepository.CodeExistsAsync(code),
            nameof(input.Name),
            FieldRules.NameProducesExistingCodeMessage);

        var entity = new ChargeType
        {
            Name = input.Name,
            Code = code,
            Behavior = input.Behavior,
            SortOrder = input.SortOrder,
            IsActive = false,
            IsSystem = false
        };

        await chargeTypeRepository.AddAsync(entity);
        await uow.SaveChangesAsync();
        return entity.Id;
    }

    public async Task UpdateAsync(EditInput input)
    {
        var id = input.ChargeTypeId;
        var entity = Guard.NotFound(await chargeTypeRepository.GetByIdAsync(id), $"Borç tipi {id} bulunamadı.");

        ValidateInput(input.Name, input.SortOrder);
        var code = CodeSlugger.ToRequiredCode(
            input.Name,
            ChargeTypeInputRules.CodeMaxLength,
            nameof(input.Name),
            "ChargeType.NameProducesEmptyCode");
        Guard.InvalidField(
            await chargeTypeRepository.CodeExistsAsync(code, excludeId: id),
            nameof(input.Name),
            FieldRules.NameProducesExistingCodeMessage);

        Guard.Conflict(
            entity.IsSystem && entity.IsActive && !input.IsActive,
            $"'{entity.Name}' bir sistem kaydıdır ve pasif yapılamaz.",
            "CHARGE_TYPE_SYSTEM_DEACTIVATION_FORBIDDEN");

        Guard.Conflict(
            entity.IsActive && !input.IsActive
                && await reservationRateRepository.AnyActiveByChargeTypeAsync(id),
            ActiveReservationRuleMessage,
            "CHARGE_TYPE_USED_BY_ACTIVE_RESERVATION_RULE");

        var behavior = entity.IsSystem ? entity.Behavior : input.Behavior;
        Guard.Conflict(
            entity.Behavior != behavior
                && await chargeTypeRepository.IsChargeTypeUsedAsync(id),
            "Bu borç tipi rezervasyon kuralı, rezervasyon veya tahakkuk kaleminde kullanıldığı için davranışı değiştirilemez.",
            "CHARGE_TYPE_BEHAVIOR_CHANGE_FORBIDDEN");

        if (!entity.IsActive && input.IsActive)
        {
            Guard.Conflict(
                operationalPolicyProvider.IsOnlinePaymentEnabled()
                    && !await paymentStoreRoutingRepository.HasUsableDefaultAsync(id),
                "Borç tipi aktifleştirilmeden önce kullanılabilir bir genel mağaza yönlendirmesi tanımlanmalıdır.",
                "CHARGE_TYPE_DEFAULT_STORE_REQUIRED");
        }

        entity.Name = input.Name;
        if (!entity.IsSystem)
            entity.Code = code;
        entity.Behavior = behavior;
        entity.SortOrder = input.SortOrder;
        entity.IsActive = input.IsActive;
        // entity.IsSystem hiç değiştirilmez

        await uow.SaveChangesAsync();
    }

    private static void ValidateInput(string? name, int sortOrder)
    {
        Guard.InvalidField(
            !ChargeTypeInputRules.IsNameProvided(name),
            "Name",
            "Ad zorunludur.",
            "ChargeType.NameRequired");
        Guard.InvalidField(
            !ChargeTypeInputRules.IsNameWithinLimit(name),
            "Name",
            $"Ad en fazla {ChargeTypeInputRules.NameMaxLength} karakter olabilir.",
            "ChargeType.NameTooLong");
        Guard.InvalidField(
            !ChargeTypeInputRules.IsValidSortOrder(sortOrder),
            "SortOrder",
            $"Sıra en az {ChargeTypeInputRules.SortOrderMin} olmalıdır.",
            "ChargeType.SortOrderTooSmall");
    }

    public async Task<bool> ToggleStatusAsync(ToggleChargeTypeStatusInput input)
    {
        var entity = Guard.NotFound(await chargeTypeRepository.GetByIdAsync(input.ChargeTypeId), $"Borç tipi {input.ChargeTypeId} bulunamadı.");

        if (entity.IsActive)
        {
            Guard.Conflict(entity.IsSystem, $"'{entity.Name}' bir sistem kaydıdır ve pasif yapılamaz.");
            Guard.Conflict(
                await reservationRateRepository.AnyActiveByChargeTypeAsync(input.ChargeTypeId),
                ActiveReservationRuleMessage,
                "CHARGE_TYPE_USED_BY_ACTIVE_RESERVATION_RULE");
        }
        else
        {
            Guard.Conflict(
                operationalPolicyProvider.IsOnlinePaymentEnabled()
                    && !await paymentStoreRoutingRepository.HasUsableDefaultAsync(input.ChargeTypeId),
                "Borç tipi aktifleştirilmeden önce kullanılabilir bir genel mağaza yönlendirmesi tanımlanmalıdır.",
                "CHARGE_TYPE_DEFAULT_STORE_REQUIRED");
        }

        entity.IsActive = !entity.IsActive;

        await uow.SaveChangesAsync();

        return entity.IsActive;
    }

    private const string ActiveReservationRuleMessage =
        "Bu borç tipi aktif bir rezervasyon kuralında kullanılıyor. Önce ilgili kuralı pasif yapın veya başka bir borç tipi seçin.";

    public async Task ChangeSortOrderAsync(ChangeChargeTypeSortOrderInput input)
    {
        var entity = Guard.NotFound(
            await chargeTypeRepository.GetByIdAsync(input.ChargeTypeId),
            $"Borç tipi {input.ChargeTypeId} bulunamadı.");

        Guard.InvalidField(
            !ChargeTypeInputRules.IsValidSortOrder(input.NewSortOrder),
            "SortOrder",
            $"Sıra en az {ChargeTypeInputRules.SortOrderMin} olmalıdır.",
            "ChargeType.SortOrderTooSmall");

        entity.SortOrder = input.NewSortOrder;

        await uow.SaveChangesAsync();
    }
}
