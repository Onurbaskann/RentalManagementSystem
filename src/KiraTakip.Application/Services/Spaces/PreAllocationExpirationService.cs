using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Interfaces.Spaces;

namespace KiraTakip.Services.Spaces;

public class PreAllocationExpirationService(
    IPreAllocationRepository preAllocationRepository,
    ISpaceLockRepository lockRepository,
    IBusinessClock clock) : IPreAllocationExpirationService, ITransactionalService
{
    private const string ExpiredReason = "Süre doldu";

    public async Task<List<int>> FindCandidatesAsync(FindPreAllocationExpirationCandidatesInput input)
    {
        Guard.Against(
            input.BatchSize <= 0,
            "Ön tahsis süre dolumu batch boyutu pozitif olmalıdır.",
            "PreAllocation.ExpirationInvalidBatchSize");
        return (await preAllocationRepository.GetExpiredCandidateIdsAsync(clock.Now, input.BatchSize)).ToList();
    }

    public async Task<bool> ExpireAsync(ExpirePreAllocationInput input)
    {
        Guard.Against(
            input.PreAllocationId <= 0,
            "Ön tahsis bilgisi geçersizdir.",
            "PreAllocation.ExpirationInvalidId");

        var hint = await preAllocationRepository.GetHintAsync(input.PreAllocationId);
        if (hint == null)
            return false;

        await lockRepository.AcquireTenantPreAllocationLockAsync([hint.TenantId]);
        await lockRepository.AcquireRootLockAsync([SpaceTreePolicy.GetRootId(hint.SpacePath)]);

        var now = clock.Now;
        var current = await preAllocationRepository.GetHintAsync(input.PreAllocationId);
        if (current == null || current.Status != PreAllocationStatus.Active || current.HoldUntil > now)
            return false;

        var updated = await preAllocationRepository.TryChangeStatusAsync(
            [input.PreAllocationId], PreAllocationStatus.Expired, null, ExpiredReason, now, null);
        return updated > 0;
    }
}
