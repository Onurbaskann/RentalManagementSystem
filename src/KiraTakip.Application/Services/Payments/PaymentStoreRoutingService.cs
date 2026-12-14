using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Payments;

namespace KiraTakip.Services.Payments;

public class PaymentStoreRoutingService(
    IPaymentStoreRoutingRepository routingRepository,
    IChargeTypeRepository chargeTypeRepository,
    ISpaceService spaceService,
    IStoreRepository storeRepository,
    IPaymentStoreRoutingBusinessRules businessRules,
    ISpaceLockRepository lockRepository,
    IUnitOfWork unitOfWork,
    IUniqueConstraintViolationDetector uniqueConstraintDetector,
    IPermissionScopeReader scopeReader,
    IOperationalPolicyProvider operationalPolicyProvider) : IPaymentStoreRoutingService, ITransactionalService
{
    public async Task<PaymentStoreRoutingIndexDataDto> GetManagementDataAsync(TableQuery query)
    {
        var chargeTypes = await chargeTypeRepository.GetListAsync();
        var spaces = (await spaceService.GetActiveOptionsAsync())
            .Where(item => scopeReader.IsSpaceInScope(item.Path))
            .ToList();
        var routings = await routingRepository.GetPagedListAsync(query, scopeReader.SpaceScope);
        var chains = spaces.ToDictionary(item => item.Id, item => item.NamePath);
        foreach (var routing in routings.Items)
        {
            if (routing.SpaceId is int spaceId && chains.TryGetValue(spaceId, out var chain))
                routing.ScopeName = chain;
        }

        return new PaymentStoreRoutingIndexDataDto
        {
            Routings = routings,
            HistoryCount = await routingRepository.GetHistoryCountAsync(),
            MissingDefaults = await routingRepository.GetMissingDefaultsAsync(),
            ChargeTypes = chargeTypes
                .Select(item => new ChargeTypeRoutingOptionDto(item.Id, item.Name, item.IsActive))
                .ToList(),
            Spaces = spaces,
            Stores = await storeRepository.GetRoutingOptionsAsync(),
            CanManageGeneral = scopeReader.GlobalAccess
        };
    }

    public async Task UpsertAsync(UpsertPaymentStoreRoutingInput input)
    {
        operationalPolicyProvider.EnsureOnlinePaymentEnabled();
        await lockRepository.AcquirePaymentRoutingLockAsync(SpaceLockMode.Exclusive);
        await businessRules.EnsureUpsertAllowedAsync(input);
        await businessRules.EnsureNoLeaseSplitAsync(input.ChargeTypeId, input.SpaceId, input.StoreId);

        var existing = await routingRepository.FindActiveAsync(input.ChargeTypeId, input.SpaceId);
        if (existing != null)
        {
            existing.StoreId = input.StoreId;
        }
        else
        {
            await routingRepository.AddAsync(new PaymentStoreRouting
            {
                ChargeTypeId = input.ChargeTypeId,
                SpaceId = input.SpaceId,
                StoreId = input.StoreId,
                IsActive = true
            });
        }

        await SaveWithDuplicateConflictAsync();
    }

    public async Task<int> DeactivateOverrideAsync(DeactivatePaymentStoreOverrideInput input)
    {
        operationalPolicyProvider.EnsureOnlinePaymentEnabled();
        await lockRepository.AcquirePaymentRoutingLockAsync(SpaceLockMode.Exclusive);
        var routing = await businessRules.GetActiveOverrideAsync(input.RoutingId);
        await businessRules.EnsureNoLeaseSplitAsync(routing.ChargeTypeId, routing.SpaceId, null);
        routing.IsActive = false;
        await unitOfWork.SaveChangesAsync();
        return routing.ChargeTypeId;
    }

    public Task<int?> GetOverrideChargeTypeIdAsync(GetPaymentStoreOverrideChargeTypeInput input)
        => businessRules.GetVisibleChargeTypeIdAsync(input.RoutingId);

    public Task<int?> GetDefaultStoreIdAsync(GetDefaultPaymentStoreInput input)
        => routingRepository.GetDefaultStoreIdAsync(input.ChargeTypeId);

    public Task<bool> HasUsableDefaultAsync(CheckUsableDefaultPaymentStoreInput input)
        => routingRepository.HasUsableDefaultAsync(input.ChargeTypeId);

    private async Task SaveWithDuplicateConflictAsync()
    {
        try
        {
            await unitOfWork.SaveChangesAsync();
        }
        catch (Exception exception) when (uniqueConstraintDetector.IsUniqueConstraintViolation(exception))
        {
            throw new BusinessException(
                "Bu borç tipi ve kapsam için zaten aktif bir yönlendirme bulunuyor.",
                ErrorType.Conflict,
                "PAYMENT_ROUTING_DUPLICATE");
        }
    }
}
