using KiraTakip.Data;
using KiraTakip.Domain.Common;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Repositories.Interfaces.Tenants;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Interfaces.Spaces;

namespace KiraTakip.Services.Spaces;

public class PreAllocationService(
    IPreAllocationRepository preAllocationRepository,
    ILeaseRepository leaseRepository,
    ISpaceRepository spaceRepository,
    ITenantRepository tenantRepository,
    ISpaceLockRepository lockRepository,
    IPermissionScopeReader scopeReader,
    ICurrentUserContext currentUser,
    IBusinessClock clock,
    IUnitOfWork uow) : IPreAllocationService, ITransactionalService
{
    private const string ForbiddenCode = "PreAllocation.Forbidden";
    private const string NotFoundCode = "PreAllocation.NotFound";
    private const string SpaceNotFoundCode = "PreAllocation.SpaceNotFound";
    private const string SpaceChangedCode = "PreAllocation.SpaceChanged";
    private const string TenantNotFoundCode = "PreAllocation.TenantNotFound";
    private const string TenantOutOfScopeCode = "PreAllocation.TenantOutOfScope";
    private const string TenantInactiveCode ="PreAllocation.TenantInactive";
    private const string NotActiveCode = "PreAllocation.NotActive";
    private const string BlockedByLeaseCode = "PreAllocation.BlockedByLease";
    private const string BlockedByPreAllocationCode = "PreAllocation.BlockedByPreAllocation";
    private const string ReasonTooLongCode = "PreAllocation.ReasonTooLong";
    private const string SpaceInactiveCode = "PreAllocation.SpaceInactive";
    private const string NotRentableCode = "PreAllocation.NotRentable";
    private const string NotPreAllocatableCode = "PreAllocation.NotPreAllocatable";
    private const string SpaceSharedCode = "PreAllocation.SpaceShared";
    private const string HoldUntilNotInFutureCode = "PreAllocation.HoldUntilNotInFuture";
    private const string StartAfterEndCode = "PreAllocation.StartAfterEnd";

    private const string HoldUntilField = "HoldUntil";
    private const string EndDateField = "EndDate";
    private const string ReasonField = "Reason";
    private const int ReasonMaxLength = 500;

    private const string SpaceNotFoundMessage = "Alan bulunamadı.";
    private const string NotFoundMessage = "Ön tahsis bulunamadı.";
    private const string ForbiddenMessage = "Bu alan için yetkiniz yok.";
    private const string HoldUntilMessage = "Tutma süresi gelecekte olmalıdır.";
    private const string SystemUserId = "system";

    public async Task<PagedResult<PreAllocationDto>> GetPageAsync(TableQuery query, PreAllocationFilter filter)
    {
        var now = clock.Now;
        var page = await preAllocationRepository.GetPagedAsync(query, filter, now, scopeReader.SpaceScope);
        foreach (var item in page.Items)
            item.DisplayStatus = GetDisplayStatus(item.Status, item.HoldUntil, now);
        return page;
    }

    public async Task<PreAllocationDto> GetByIdAsync(int id)
    {
        var item = Guard.NotFound(
            await preAllocationRepository.GetDetailAsync(id, scopeReader.SpaceScope), NotFoundMessage, NotFoundCode);
        item.DisplayStatus = GetDisplayStatus(item.Status, item.HoldUntil, clock.Now);
        return item;
    }

    public Task<List<SpaceOptionDto>> GetCreatableSpacesAsync()
        => preAllocationRepository.GetCreatableSpacesAsync(scopeReader.SpaceScope);

    public async Task<int> CreateAsync(CreatePreAllocationInput input)
    {
        var hint = Guard.NotFound(
            await spaceRepository.GetNoTrackingAsync(input.SpaceId), SpaceNotFoundMessage, SpaceNotFoundCode);
        EnsureInScope(hint.Path);

        Guard.InvalidField(!FieldRules.IsDateProvided(input.StartDate), nameof(input.StartDate),
            "Başlangıç tarihi zorunludur.", "PreAllocation.StartDateRequired");
        Guard.InvalidField(!FieldRules.IsDateProvided(input.EndDate), nameof(input.EndDate),
            "Bitiş tarihi zorunludur.", "PreAllocation.EndDateRequired");

        var rootId = SpaceTreePolicy.GetRootId(hint.Path);
        await lockRepository.AcquireTenantPreAllocationLockAsync([input.TenantId]);
        await lockRepository.AcquireRootLockAsync([rootId]);

        var space = Guard.NotFound(
            await spaceRepository.GetByIdAsync(input.SpaceId), SpaceNotFoundMessage, SpaceNotFoundCode);
        Guard.Conflict(SpaceTreePolicy.GetRootId(space.Path) != rootId, "Alan değişti.", SpaceChangedCode);

        var now = clock.Now;
        ThrowIfViolations(PreAllocationPolicy.GetCreateViolations(
            space.IsActive,
            space.Usage,
            space.IsPreAllocatable,
            space.IsShared,
            now,
            input.HoldUntil,
            input.StartDate,
            input.EndDate));

        var start = input.StartDate.Date;
        var end = input.EndDate.Date;
        IReadOnlyCollection<string> paths = [space.Path];
        var records = (await leaseRepository.GetLeaseOccupancyAsync(paths, start, end))
            .Concat(await preAllocationRepository.GetActiveOverlappingAsync(paths, start, end, now));
        var blockers = SpaceOccupancyPolicy.GetBlockers((space.Id, space.Path), start, end, records, OccupancyExclusions.None);
        ThrowIfBlocked(blockers);

        var tenant = await tenantRepository.GetActiveByIdAsync(input.TenantId);
        if (tenant == null)
        {
            Guard.Conflict(await tenantRepository.IsInactiveAsync(input.TenantId), "Pasif kiracıya ön tahsis yapılamaz.", TenantInactiveCode);
            throw new BusinessException("Kiracı bulunamadı.", ErrorType.NotFound, TenantNotFoundCode);
        }

        Guard.Forbidden(
            !await leaseRepository.IsTenantInScopeAsync(input.TenantId, scopeReader.SpaceScope),
            "Seçilen kiracı yetki kapsamınızın dışındadır.",
            TenantOutOfScopeCode);

        var entity = new PreAllocation
        {
            SpaceId = space.Id,
            TenantId = input.TenantId,
            StartDate = start,
            EndDate = end,
            HoldUntil = input.HoldUntil,
            Status = PreAllocationStatus.Active
        };
        await preAllocationRepository.AddAsync(entity);
        await uow.SaveChangesAsync();
        return entity.Id;
    }

    public async Task ExtendAsync(int id, DateTime newHoldUntil)
    {
        var entity = await LockAndLoadAsync(id);
        var now = clock.Now;
        Guard.Conflict(!PreAllocationPolicy.IsActive(entity.Status, entity.HoldUntil, now), "Yalnız aktif ön tahsis uzatılabilir.", NotActiveCode);
        Guard.InvalidField(!PreAllocationPolicy.CanExtend(entity.Status, entity.HoldUntil, newHoldUntil, now), HoldUntilField, HoldUntilMessage, HoldUntilNotInFutureCode);

        entity.HoldUntil = newHoldUntil;
        await uow.SaveChangesAsync();
    }

    public async Task CancelAsync(int id, string? reason)
    {
        var trimmed = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        Guard.InvalidField(trimmed?.Length > ReasonMaxLength, ReasonField, $"Neden en fazla {ReasonMaxLength} karakter olabilir.", ReasonTooLongCode);

        var entity = await LockAndLoadAsync(id);
        var now = clock.Now;
        Guard.Conflict(!PreAllocationPolicy.CanCancel(entity.Status, entity.HoldUntil, now), "Yalnız aktif ön tahsis iptal edilebilir.", NotActiveCode);

        entity.Status = PreAllocationStatus.Cancelled;
        entity.StatusReason = trimmed;
        entity.StatusChangedAt = now;
        entity.StatusChangedBy = currentUser.UserId ?? SystemUserId;
        await uow.SaveChangesAsync();
    }

    private async Task<PreAllocation> LockAndLoadAsync(int id)
    {
        var hint = Guard.NotFound(await preAllocationRepository.GetHintAsync(id), NotFoundMessage, NotFoundCode);
        EnsureInScope(hint.SpacePath);

        await lockRepository.AcquireTenantPreAllocationLockAsync([hint.TenantId]);
        await lockRepository.AcquireRootLockAsync([SpaceTreePolicy.GetRootId(hint.SpacePath)]);

        return Guard.NotFound(await preAllocationRepository.GetByIdAsync(id), NotFoundMessage, NotFoundCode);
    }

    private void EnsureInScope(string spacePath)
        => Guard.Forbidden(!scopeReader.IsSpaceInScope(spacePath), ForbiddenMessage, ForbiddenCode);

    private static PreAllocationDisplayStatus GetDisplayStatus(PreAllocationStatus status, DateTime holdUntil, DateTime now)
        => status switch
        {
            PreAllocationStatus.Active => PreAllocationPolicy.IsActive(status, holdUntil, now)
                ? PreAllocationDisplayStatus.Active
                : PreAllocationDisplayStatus.HoldElapsed,
            PreAllocationStatus.Converted => PreAllocationDisplayStatus.Converted,
            PreAllocationStatus.Removed => PreAllocationDisplayStatus.Removed,
            PreAllocationStatus.Expired => PreAllocationDisplayStatus.Expired,
            _ => PreAllocationDisplayStatus.Cancelled
        };

    private static void ThrowIfViolations(IReadOnlyList<PreAllocationViolation> violations)
    {
        if (violations.Count == 0)
            return;

        var first = violations[0];
        var message = string.Join(" ", violations.Select(Message));
        switch (first)
        {
            case PreAllocationViolation.HoldUntilNotInFuture:
                throw new BusinessValidationException(HoldUntilField, message, HoldUntilNotInFutureCode);
            case PreAllocationViolation.StartAfterEnd:
                throw new BusinessValidationException(EndDateField, message, StartAfterEndCode);
            default:
                Guard.Conflict(true, message, Code(first));
                break;
        }
    }

    private static void ThrowIfBlocked(IReadOnlyList<OccupancyRecord> blockers)
    {
        if (blockers.Count == 0)
            return;

        var byLease = blockers.Any(b => b.Kind == OccupancyKind.Lease);
        Guard.Conflict(
            true,
            byLease
                ? "Seçilen tarih aralığında alan veya bağlı alanlar için sözleşme var."
                : "Seçilen tarih aralığında alan veya bağlı alanlar için aktif ön tahsis var.",
            byLease ? BlockedByLeaseCode : BlockedByPreAllocationCode);
    }

    private static string Code(PreAllocationViolation violation) => violation switch
    {
        PreAllocationViolation.SpaceInactive => SpaceInactiveCode,
        PreAllocationViolation.NotRentable => NotRentableCode,
        PreAllocationViolation.NotPreAllocatable => NotPreAllocatableCode,
        PreAllocationViolation.SpaceShared => SpaceSharedCode,
        PreAllocationViolation.HoldUntilNotInFuture => HoldUntilNotInFutureCode,
        _ => StartAfterEndCode
    };

    private static string Message(PreAllocationViolation violation) => violation switch
    {
        PreAllocationViolation.SpaceInactive => "Pasif alana ön tahsis yapılamaz.",
        PreAllocationViolation.NotRentable => "Yalnız kiralanabilir alana ön tahsis yapılabilir.",
        PreAllocationViolation.NotPreAllocatable => "Alan ön tahsise açık değil.",
        PreAllocationViolation.SpaceShared => "Paylaşımlı alana ön tahsis yapılamaz.",
        PreAllocationViolation.HoldUntilNotInFuture => HoldUntilMessage,
        _ => "Başlangıç tarihi bitiş tarihinden sonra olamaz."
    };
}
