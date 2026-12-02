using KiraTakip.Models.Common;
using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Common;
using KiraTakip.Repositories.Interfaces.Payments;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Repositories.Payments;

public class PaymentStoreRoutingRepository(ApplicationDbContext context)
    : RepositoryBase<PaymentStoreRouting>(context), IPaymentStoreRoutingRepository
{
    public Task<PagedResult<PaymentStoreRoutingListItemDto>> GetPagedListAsync(TableQuery tableQuery, SpaceAccessScope scope)
    {
        var query = _dbSet.AsNoTracking();
        if (!scope.HasGlobalAccess)
        {
            var roots = scope.RootPaths.ToList();
            query = query.Where(routing =>
                routing.SpaceId == null || roots.Any(root => routing.Space!.Path.StartsWith(root)));
        }

        if (!string.IsNullOrWhiteSpace(tableQuery.Q))
        {
            var search = tableQuery.Q.Trim();
            query = query.Where(routing =>
                routing.ChargeType.Name.Contains(search) ||
                routing.ChargeType.Code.Contains(search) ||
                routing.Store.Name.Contains(search) ||
                routing.Store.Code.Contains(search) ||
                (routing.Space != null && routing.Space.Name.Contains(search)));
        }

        if (string.Equals(tableQuery.Source, "General", StringComparison.OrdinalIgnoreCase))
            query = query.Where(r => r.SpaceId == null);
        else if (string.Equals(tableQuery.Source, "Space", StringComparison.OrdinalIgnoreCase))
            query = query.Where(r => r.SpaceId != null);

        query = string.Equals(tableQuery.Status, "gecmis", StringComparison.OrdinalIgnoreCase)
            ? query.Where(r => !r.IsActive)
            : query.Where(r => r.IsActive);

        var items = query
            .OrderByDescending(routing => routing.IsActive)
            .ThenBy(routing => routing.ChargeType.SortOrder)
            .ThenBy(routing => routing.SpaceId == null ? 0 : 1)
            .ThenBy(routing => routing.Space != null ? routing.Space.Path : string.Empty)
            .ThenBy(routing => routing.Id)
            .Select(routing => new PaymentStoreRoutingListItemDto
            {
                Id = routing.Id,
                ChargeTypeId = routing.ChargeTypeId,
                ChargeTypeName = routing.ChargeType.Name,
                ChargeTypeCode = routing.ChargeType.Code,
                ScopeName = routing.Space != null ? routing.Space.Name : "Tüm alanlar",
                SpaceId = routing.SpaceId,
                StoreId = routing.StoreId,
                StoreName = routing.Store.Name,
                StoreCode = routing.Store.Code,
                IsStoreActive = routing.Store.IsActive,
                HasActiveStoreAccount = routing.Store.Accounts.Count(account => account.IsActive) == 1,
                ProviderCode = routing.Store.Accounts
                    .Where(account => account.IsActive)
                    .Select(account => account.ProviderCode)
                    .FirstOrDefault(),
                Currency = routing.Store.Accounts
                    .Where(account => account.IsActive)
                    .Select(account => account.Currency)
                    .FirstOrDefault(),
                IsActive = routing.IsActive
            });

        return GetPagedResultAsync(query, items, tableQuery);
    }

    public Task<int> GetHistoryCountAsync()
        => _dbSet.AsNoTracking().CountAsync(routing => !routing.IsActive);

    public Task<List<MissingDefaultRoutingDto>> GetMissingDefaultsAsync()
        => _ctx.ChargeTypes.AsNoTracking()
            .Where(chargeType => !_dbSet.Any(routing =>
                routing.ChargeTypeId == chargeType.Id &&
                routing.SpaceId == null &&
                routing.IsActive &&
                routing.Store.IsActive &&
                routing.Store.Accounts.Count(account => account.IsActive) == 1))
            .OrderBy(chargeType => chargeType.SortOrder)
            .ThenBy(chargeType => chargeType.Name)
            .Select(chargeType => new MissingDefaultRoutingDto(
                chargeType.Id,
                chargeType.Name,
                chargeType.Code,
                chargeType.IsActive))
            .ToListAsync();

    public Task<PaymentStoreRouting?> FindActiveAsync(
        int chargeTypeId,
        int? spaceId,
        bool tracking = true)
    {
        IQueryable<PaymentStoreRouting> query = _dbSet;
        if (!tracking) query = query.AsNoTracking();
        return query.FirstOrDefaultAsync(routing =>
            routing.ChargeTypeId == chargeTypeId &&
            routing.SpaceId == spaceId &&
            routing.IsActive);
    }

    public Task<PaymentStoreRouting?> GetTrackedByIdAsync(int id)
        => _dbSet.FirstOrDefaultAsync(routing => routing.Id == id);

    public Task<int?> GetDefaultStoreIdAsync(int chargeTypeId)
        => _dbSet.AsNoTracking()
            .Where(routing =>
                routing.ChargeTypeId == chargeTypeId &&
                routing.SpaceId == null &&
                routing.IsActive)
            .Select(routing => (int?)routing.StoreId)
            .FirstOrDefaultAsync();

    public Task<bool> HasUsableDefaultAsync(int chargeTypeId)
        => _dbSet.AsNoTracking().AnyAsync(routing =>
            routing.ChargeTypeId == chargeTypeId &&
            routing.SpaceId == null &&
            routing.IsActive &&
            routing.Store.IsActive &&
            routing.Store.Accounts.Count(account => account.IsActive) == 1);

    public async Task<PaymentRoutingResolutionCandidateDto?> GetResolutionCandidateAsync(
        int chargeTypeId,
        int? spaceId,
        CancellationToken cancellationToken = default)
    {
        var candidateSpaceIds = new List<int>();
        if (spaceId.HasValue)
        {
            var path = await _ctx.Spaces.AsNoTracking()
                .Where(item => item.Id == spaceId.Value)
                .Select(item => item.Path)
                .FirstOrDefaultAsync(cancellationToken);
            if (path == null) return null;

            candidateSpaceIds.AddRange(SpaceTreePolicy.GetAncestorIds(path));
            candidateSpaceIds.Add(spaceId.Value);
        }

        var routing = await _dbSet.AsNoTracking()
            .Where(item => item.IsActive && item.ChargeTypeId == chargeTypeId &&
                (item.SpaceId == null || candidateSpaceIds.Contains(item.SpaceId.Value)))
            .OrderByDescending(item => item.SpaceId == null ? -1 : item.Space!.Depth)
            .Select(item => new PaymentRoutingResolutionCandidateDto
            {
                SpaceId = spaceId,
                RoutingId = item.Id,
                MatchedSpaceId = item.SpaceId,
                StoreId = item.StoreId,
                IsStoreActive = item.Store.IsActive,
                ActiveAccountCount = item.Store.Accounts.Count(account => account.IsActive),
                StoreAccountId = item.Store.Accounts
                    .Where(account => account.IsActive)
                    .Select(account => (int?)account.Id)
                    .FirstOrDefault(),
                ProviderCode = item.Store.Accounts
                    .Where(account => account.IsActive)
                    .Select(account => account.ProviderCode)
                    .FirstOrDefault(),
                Currency = item.Store.Accounts
                    .Where(account => account.IsActive)
                    .Select(account => account.Currency)
                    .FirstOrDefault()
            })
            .FirstOrDefaultAsync(cancellationToken);

        return routing ?? new PaymentRoutingResolutionCandidateDto { SpaceId = spaceId };
    }

    public Task<bool> HasActiveRoutingForStoreAsync(int storeId)
        => _dbSet.AsNoTracking().AnyAsync(routing => routing.StoreId == storeId && routing.IsActive);

    public Task<List<RoutingEntryDto>> GetActiveEntriesAsync(int chargeTypeId)
        => _dbSet.AsNoTracking()
            .Where(routing => routing.IsActive && routing.ChargeTypeId == chargeTypeId)
            .Select(routing => new RoutingEntryDto(
                routing.SpaceId,
                routing.Space != null ? routing.Space.Path : null,
                routing.StoreId))
            .ToListAsync();

    public async Task<List<RoutingScanLeaseDto>> GetLeaseScanCandidatesAsync(int chargeTypeId, DateTime today)
    {
        var rows = await _ctx.Leases.AsNoTracking()
            .Where(lease => !lease.IsDeleted
                && lease.Areas.Count(area => !area.IsDeleted) >= 2
                && (lease.Status == LeaseStatus.Active
                    || lease.Status == LeaseStatus.Draft
                    || lease.Status == LeaseStatus.RevisionRequested
                    || (lease.Status == LeaseStatus.Terminated && lease.TerminationDate > today)
                    || _ctx.ChargeLineItems.Any(item => !item.IsDeleted
                        && item.ChargeTypeId == chargeTypeId
                        && item.TotalAmount > item.PaidAmount
                        && !item.Charge.IsDeleted
                        && item.Charge.LeaseId == lease.Id
                        && item.Charge.Status != ChargeStatus.Cancelled)))
            .Select(lease => new
            {
                lease.Id,
                lease.LeaseNo,
                TenantName = lease.Tenant.Name,
                IsFrozen = lease.LeaseRates.Any(rate => !rate.IsDeleted && rate.FrozenAt != null),
                Areas = lease.Areas
                    .Where(area => !area.IsDeleted)
                    .Select(area => new { area.Id, area.SpaceId, area.Space.Path, area.SnapshotName })
                    .ToList(),
                Rates = lease.LeaseRates
                    .Where(rate => !rate.IsDeleted && rate.ChargeTypeId == chargeTypeId)
                    .Select(rate => new { rate.LeaseAreaId, rate.EffectiveFrom, rate.Source })
                    .ToList()
            })
            .ToListAsync();

        var leaseIds = rows.Select(row => row.Id).ToList();
        var debtItems = await _ctx.ChargeLineItems.AsNoTracking()
            .Where(item => !item.IsDeleted
                && item.ChargeTypeId == chargeTypeId
                && item.TotalAmount > item.PaidAmount
                && !item.Charge.IsDeleted
                && item.Charge.Status != ChargeStatus.Cancelled
                && item.Charge.LeaseId != null
                && leaseIds.Contains(item.Charge.LeaseId.Value))
            .Select(item => new
            {
                LeaseId = item.Charge.LeaseId!.Value,
                Paths = item.Details
                    .Where(detail => !detail.IsDeleted)
                    .Select(detail => detail.LeaseArea.Space.Path)
                    .ToList()
            })
            .ToListAsync();
        var debtGroupsByLease = debtItems
            .GroupBy(item => item.LeaseId)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Paths));

        var monthStart = new DateTime(today.Year, today.Month, 1);
        return rows
            .Select(row =>
            {
                var tariffPaths = row.Areas
                    .Where(area => !row.IsFrozen || IsChargedFromNow(
                        row.Rates.Where(rate => rate.LeaseAreaId == area.Id)
                            .Select(rate => (rate.EffectiveFrom, rate.Source)),
                        monthStart))
                    .Select(area => area.Path)
                    .ToList();
                var groups = new List<IReadOnlyList<string>> { tariffPaths };
                if (debtGroupsByLease.TryGetValue(row.Id, out var debtGroups))
                    groups.AddRange(debtGroups.Select(paths => (IReadOnlyList<string>)paths.Distinct().ToList()));
                return new RoutingScanLeaseDto(
                    row.Id,
                    row.LeaseNo,
                    row.TenantName,
                    groups.Where(group => group.Count >= 2).ToList(),
                    row.Areas.Select(area => area.Path).ToList());
            })
            .Where(lease => lease.ChargedPathGroups.Count > 0)
            .ToList();
    }

    private static bool IsChargedFromNow(IEnumerable<(DateTime EffectiveFrom, LeaseRateSource Source)> rates, DateTime monthStart)
    {
        var list = rates.ToList();
        var current = list.Where(rate => rate.EffectiveFrom <= monthStart)
            .OrderByDescending(rate => rate.EffectiveFrom)
            .Select(rate => (DateTime?)rate.EffectiveFrom)
            .FirstOrDefault();
        return list.Any(rate => rate.Source != LeaseRateSource.NotCharged
            && (rate.EffectiveFrom > monthStart || rate.EffectiveFrom == current));
    }
}
