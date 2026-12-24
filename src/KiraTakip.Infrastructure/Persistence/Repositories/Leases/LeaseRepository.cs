using System.Linq.Expressions;
using KiraTakip.Models.Common;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Data;
using KiraTakip.Domain.Leases;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Common;
using KiraTakip.Repositories.Interfaces.Leases;
using Microsoft.EntityFrameworkCore;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Repositories.Leases;

public class LeaseRepository(ApplicationDbContext ctx, IBusinessClock clock) : RepositoryBase<Lease>(ctx), ILeaseRepository
{
    private const string NamePathSeparator = " / ";

    private static readonly LeaseStatus[] TenantVisibleStatuses =
        [LeaseStatus.Active, LeaseStatus.Ended, LeaseStatus.Terminated];

    private static readonly Expression<Func<Lease, LeaseListItemDto>> ListItemProjection = lease => new LeaseListItemDto
    {
        Id = lease.Id,
        LeaseNo = lease.LeaseNo,
        TenantId = lease.TenantId,
        TenantDisplayName = lease.Tenant.DisplayName,
        TenantCategoryName = lease.Tenant.TenantCategory != null ? lease.Tenant.TenantCategory.Name : string.Empty,
        Area = lease.Areas
            .OrderBy(area => area.Id)
            .Select(area => new LeaseAreaDto
            {
                SpaceId = area.SpaceId,
                SpaceName = area.Space.Name,
                SpaceIdPath = area.Space.Path,
                SpaceArea = area.Space.Area,
                RentedArea = area.RentedArea,
                SnapshotCode = area.SnapshotCode,
                SnapshotName = area.SnapshotName,
                SnapshotTypeName = area.SnapshotTypeName,
                SnapshotUsage = area.SnapshotUsage,
                SnapshotArea = area.SnapshotArea,
                SnapshotPath = area.SnapshotPath
            })
            .FirstOrDefault(),
        StartDate = lease.StartDate,
        EndDate = lease.EndDate,
        TerminationDate = lease.TerminationDate,
        MonthlyAmount = 0,
        BillingPeriod = lease.BillingPeriod,
        IsRentFree = lease.IsRentFree,
        Status = lease.Status
    };

    public async Task<List<LeaseListItemDto>> GetListAsync(string? filter, SpaceAccessScope scope, bool anchoredMonthly)
    {
        var now = clock.Now;
        var query = ApplyScope(_dbSet.AsNoTracking(), scope);

        query = filter switch
        {
            "aktif" => query.Where(s => s.Status == LeaseStatus.Active && s.StartDate <= now && s.EndDate >= now),
            "surek" => query.Where(s => s.Status == LeaseStatus.Active && s.StartDate <= now && s.EndDate >= now && s.EndDate <= now.AddDays(30)),
            "gecmis" => query.Where(s => s.Status == LeaseStatus.Ended),
            "feshedildi" => query.Where(s => s.Status == LeaseStatus.Terminated),
            "onaybekliyor" => query.Where(s => s.Status == LeaseStatus.Draft),
            "tufebekleyen" => query.Where(PendingTufeIncrease(now.Date, anchoredMonthly)),
            "revizyon" => query.Where(s => s.Status == LeaseStatus.RevisionRequested),
            "tum" => query,
            _ => query
        };

        return await query
            .OrderByDescending(s => s.StartDate)
            .Select(ListItemProjection)
            .ToListAsync();
    }

    public Task<LeaseDetailDto?> GetDetailsAsync(int id, SpaceAccessScope scope)
        => ProjectDetails(ApplyScope(_dbSet.AsNoTracking().Where(lease => lease.Id == id), scope))
            .FirstOrDefaultAsync();

    public Task<LeaseDetailDto?> GetTenantDetailsAsync(
        int leaseId,
        int tenantId,
        SpaceAccessScope scope)
    {
        var query = _dbSet.AsNoTracking().Where(lease =>
            lease.Id == leaseId
            && lease.TenantId == tenantId
            && TenantVisibleStatuses.Contains(lease.Status));

        return ProjectDetails(ApplyScope(query, scope)).FirstOrDefaultAsync();
    }

    public async Task<PagedResult<LeaseListItemDto>> GetPagedListAsync(
        TableQuery tableQuery,
        string? filter,
        SpaceAccessScope scope,
        bool anchoredMonthly)
    {
        var now = clock.Now;
        var query = ApplyScope(_dbSet.AsNoTracking(), scope);

        query = filter switch
        {
            "aktif" => query.Where(lease => lease.Status == LeaseStatus.Active && lease.StartDate <= now && lease.EndDate >= now),
            "surek" => query.Where(lease => lease.Status == LeaseStatus.Active && lease.StartDate <= now && lease.EndDate >= now && lease.EndDate <= now.AddDays(30)),
            "gecmis" => query.Where(lease => lease.Status == LeaseStatus.Ended),
            "feshedildi" => query.Where(lease => lease.Status == LeaseStatus.Terminated),
            "onaybekliyor" => query.Where(lease => lease.Status == LeaseStatus.Draft),
            "tufebekleyen" => query.Where(PendingTufeIncrease(now.Date, anchoredMonthly)),
            "revizyon" => query.Where(lease => lease.Status == LeaseStatus.RevisionRequested),
            _ => query.Where(lease => lease.Status != LeaseStatus.Terminated)
        };

        if (!string.IsNullOrWhiteSpace(tableQuery.Q))
        {
            var search = tableQuery.Q.Trim();
            query = query.Where(lease =>
                EF.Functions.Like(lease.Tenant.Name, $"%{search}%")
                || lease.Areas.Any(area =>
                    EF.Functions.Like(area.SnapshotPath, $"%{search}%")
                    || EF.Functions.Like(area.Space.Name, $"%{search}%"))
                || EF.Functions.Like(lease.LeaseNo, $"%{search}%"));
        }

        var itemsQuery = query
            .OrderByDescending(lease => lease.StartDate)
            .ThenByDescending(lease => lease.Id)
            .Select(ListItemProjection);

        return await GetPagedResultAsync(query, itemsQuery, tableQuery);
    }

    public async Task<PagedResult<LeaseListItemDto>> GetTenantPortalPagedListAsync(
        int tenantId,
        TableQuery tableQuery,
        SpaceAccessScope scope)
    {
        var query = ApplyScope(
            _dbSet.AsNoTracking().Where(lease =>
                lease.TenantId == tenantId
                && TenantVisibleStatuses.Contains(lease.Status)),
            scope);

        if (!string.IsNullOrWhiteSpace(tableQuery.Q))
        {
            var search = tableQuery.Q.Trim();
            query = query.Where(lease =>
                lease.Areas.Any(area =>
                    EF.Functions.Like(area.SnapshotPath, $"%{search}%")
                    || EF.Functions.Like(area.Space.Name, $"%{search}%"))
                || EF.Functions.Like(lease.LeaseNo, $"%{search}%"));
        }

        var itemsQuery = query
            .OrderByDescending(lease => lease.StartDate)
            .ThenByDescending(lease => lease.Id)
            .Select(ListItemProjection);

        return await GetPagedResultAsync(query, itemsQuery, tableQuery);
    }

    private static IQueryable<LeaseDetailDto> ProjectDetails(IQueryable<Lease> query)
        => query.Select(s => new LeaseDetailDto
        {
            Id = s.Id,
            LeaseNo = s.LeaseNo,
            TenantId = s.TenantId,
            TenantDisplayName = s.Tenant.DisplayName,
            TenantPhone = s.Tenant.Phone,
            TenantEmail = s.Tenant.Email,
            TenantCategoryId = s.Tenant.TenantCategoryId,
            TenantCategoryName = s.Tenant.TenantCategory != null ? s.Tenant.TenantCategory.Name : string.Empty,
            Areas = s.Areas
                .OrderBy(area => area.Id)
                .Select(area => new LeaseAreaDto
                {
                    SpaceId = area.SpaceId,
                    SpaceName = area.Space.Name,
                    SpaceIdPath = area.Space.Path,
                    SpaceArea = area.Space.Area,
                    RentedArea = area.RentedArea,
                    SnapshotCode = area.SnapshotCode,
                    SnapshotName = area.SnapshotName,
                    SnapshotTypeName = area.SnapshotTypeName,
                    SnapshotUsage = area.SnapshotUsage,
                    SnapshotArea = area.SnapshotArea,
                    SnapshotPath = area.SnapshotPath
                })
                .ToList(),
            LeaseGroupId = s.LeaseGroupId,
            StartDate = s.StartDate,
            EndDate = s.EndDate,
            Description = s.Description,
            Status = s.Status,
            TerminationDate = s.TerminationDate,
            TerminationReason = s.TerminationReason,
            IsVatApplied = s.IsKdvApplied,
            IsRentFree = s.IsRentFree,
            BillingPeriod = s.BillingPeriod,
            IsTufeIncreaseEnabled = s.IsTufeIncreaseEnabled,
            PerformanceBondAmount = s.PerformanceBondAmount,
            PaymentGraceDays = s.PaymentGraceDays,
            ActivityLog = s.ActivityLog
                    .OrderByDescending(ig => ig.TransactionDate)
                    .Select(ig => new LeaseActivityLogDto
                    {
                        Id = ig.Id,
                        TransactionDate = ig.TransactionDate,
                        ActivityType = ig.ActivityType,
                        Description = ig.Description,
                        OldRentAmount = ig.OldRentAmount,
                        NewRentAmount = ig.NewRentAmount,
                        OldEndDate = ig.OldEndDate,
                        NewEndDate = ig.NewEndDate,
                        InflationRate = ig.InflationRate,
                        IsKdvApplied = ig.IsKdvApplied ?? false,
                        KdvRate = ig.KdvRate,
                        KdvAmount = ig.KdvAmount,
                        KdvIncludedAmount = ig.KdvIncludedAmount
                    }).ToList(),
            LeaseRateOverrides = s.LeaseRates
                    .Where(st => st.Source == LeaseRateSource.LeaseSpecific
                        && st.CalculationMethod != null && st.UnitValue != null && st.KdvRate != null
                        && st.LeaseAreaId == s.LeaseRates
                            .Where(other => other.ChargeTypeId == st.ChargeTypeId
                                && other.Source == LeaseRateSource.LeaseSpecific && other.UnitValue != null)
                            .Min(other => other.LeaseAreaId)
                        && st.EffectiveFrom == s.LeaseRates
                            .Where(other => other.ChargeTypeId == st.ChargeTypeId && other.LeaseAreaId == st.LeaseAreaId
                                && other.Source == LeaseRateSource.LeaseSpecific && other.UnitValue != null)
                            .Max(other => other.EffectiveFrom))
                    .Select(st => new LeaseRateDto
                    {
                        Id = st.Id,
                        ChargeTypeId = st.ChargeTypeId,
                        ChargeTypeCode = st.ChargeType.Code,
                        ChargeTypeName = st.ChargeType.Name,
                        ChargeTypeBehavior = st.ChargeType.Behavior,
                        UnitValue = st.UnitValue!.Value,
                        CalculationMethod = st.CalculationMethod!.Value,
                        VatRate = st.KdvRate!.Value
                    }).ToList()
        });

    public async Task<List<LeaseListItemDto>> GetByTenantIdAsync(int tenantId, SpaceAccessScope scope)
    {
        var query = ApplyScope(_dbSet.AsNoTracking().Where(s => s.TenantId == tenantId), scope);

        return await query
            .OrderByDescending(s => s.StartDate)
            .Select(ListItemProjection)
            .ToListAsync();
    }

    public async Task<List<LeaseListItemDto>> GetBySpaceIdsAsync(
        IReadOnlyCollection<int> spaceIds,
        int excludeLeaseId,
        SpaceAccessScope scope)
    {
        if (spaceIds.Count == 0) return [];

        var ids = spaceIds.ToList();
        var query = _dbSet.AsNoTracking().Where(lease =>
            lease.Id != excludeLeaseId
            && lease.Areas.Any(area => ids.Contains(area.SpaceId)));

        return await ApplyScope(query, scope)
            .OrderByDescending(s => s.StartDate)
            .Select(ListItemProjection)
            .ToListAsync();
    }

    private IQueryable<Lease> SubtreeQuery(string spacePath, SpaceAccessScope scope)
        => ApplyScope(
            _dbSet.AsNoTracking().Where(lease => lease.Areas.Any(area => area.Space.Path.StartsWith(spacePath))),
            scope);

    public async Task<PagedResult<LeaseListItemDto>> GetSubtreePagedListAsync(
        string spacePath,
        TableQuery tableQuery,
        SpaceAccessScope scope)
    {
        var query = SubtreeQuery(spacePath, scope);
        var itemsQuery = query
            .OrderByDescending(lease => lease.StartDate)
            .ThenByDescending(lease => lease.Id)
            .Select(ListItemProjection);

        var page = await GetPagedResultAsync(query, itemsQuery, tableQuery);
        var ids = page.Items.Select(item => item.Id).ToList();
        if (ids.Count == 0) return page;

        var counts = await ctx.LeaseAreas.AsNoTracking()
            .Where(area => ids.Contains(area.LeaseId) && !area.IsDeleted)
            .GroupBy(area => area.LeaseId)
            .Select(group => new { LeaseId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.LeaseId, row => row.Count);
        foreach (var item in page.Items)
            item.AreaCount = counts.GetValueOrDefault(item.Id);
        return page;
    }

    public Task<int> CountSubtreeAsync(string spacePath, SpaceAccessScope scope)
        => SubtreeQuery(spacePath, scope).CountAsync();

    public async Task<List<SpaceActiveTenantRow>> GetActiveTenantRowsAsync(
        IReadOnlyCollection<int> spaceIds,
        SpaceAccessScope scope)
    {
        if (spaceIds.Count == 0) return [];

        var ids = spaceIds.ToList();
        var today = clock.Today;
        var requested = ctx.Spaces.AsNoTracking().Where(space => ids.Contains(space.Id));
        if (!scope.HasGlobalAccess)
        {
            var roots = scope.RootPaths.ToList();
            requested = requested.Where(space => roots.Any(root => space.Path.StartsWith(root)));
        }

        var chains = (await requested.Select(space => new { space.Id, space.Path }).ToListAsync())
            .ToDictionary(
                space => space.Id,
                space => SpaceTreePolicy.GetAncestorIds(space.Path).Append(space.Id).ToList());
        if (chains.Count == 0) return [];

        var holderIds = chains.Values.SelectMany(chain => chain).Distinct().ToList();
        var candidates = await ctx.LeaseAreas.AsNoTracking()
            .Where(area => holderIds.Contains(area.SpaceId)
                && !area.IsDeleted
                && !area.Lease.IsDeleted
                && area.Lease.StartDate.Date <= today)
            .Select(area => new
            {
                area.SpaceId,
                area.LeaseId,
                area.Lease.TenantId,
                TenantName = area.Lease.Tenant.DisplayName,
                area.Lease.LeaseGroupId,
                area.Lease.Status,
                area.Lease.StartDate,
                area.Lease.EndDate,
                area.Lease.TerminationDate
            })
            .ToListAsync();
        var rows = candidates
            .Where(row => SpaceOccupancyPolicy.LeaseHoldRange(row.Status, row.StartDate, row.EndDate, row.TerminationDate)
                is { } hold && hold.From <= today && hold.To >= today)
            .ToList();
        if (rows.Count == 0) return [];

        var leaseIds = rows.Select(row => row.LeaseId).Distinct().ToList();
        var visible = (await ApplyScope(_dbSet.AsNoTracking().Where(lease => leaseIds.Contains(lease.Id)), scope)
            .Select(lease => lease.Id)
            .ToListAsync()).ToHashSet();
        var rowsByHolder = rows.ToLookup(row => row.SpaceId);
        var result = new List<SpaceActiveTenantRow>();
        foreach (var (spaceId, chain) in chains)
        {
            var holderRows = chain.AsEnumerable().Reverse()
                .Select(holderId => rowsByHolder[holderId].ToList())
                .FirstOrDefault(list => list.Count > 0);
            if (holderRows == null) continue;
            result.AddRange(holderRows.Select(row => visible.Contains(row.LeaseId)
                ? new SpaceActiveTenantRow(
                    spaceId, row.LeaseId, row.TenantId, row.TenantName, true,
                    row.LeaseGroupId, row.Status, row.StartDate, row.EndDate, row.TerminationDate)
                : new SpaceActiveTenantRow(
                    spaceId, 0, 0, string.Empty, false,
                    null, default, default, default, null)));
        }
        return result;
    }

    public Task<int> CountActiveByTenantAsync(
        int tenantId,
        DateTime currentTime,
        SpaceAccessScope scope)
        => ApplyScope(
                _dbSet.AsNoTracking().Where(lease =>
                    lease.TenantId == tenantId
                    && lease.Status == LeaseStatus.Active
                    && lease.StartDate <= currentTime
                    && lease.EndDate >= currentTime),
                scope)
            .CountAsync();

    private static System.Linq.Expressions.Expression<Func<Lease, bool>> PendingTufeIncrease(DateTime today, bool anchoredMonthly)
        => lease => lease.Status == LeaseStatus.Active
            && lease.IsTufeIncreaseEnabled
            && lease.StartDate.AddYears(lease.ActivityLog.Count(log => log.ActivityType == LeaseActivityType.TufeIncrease) + 1) <= today
            && lease.StartDate.AddYears(lease.ActivityLog.Count(log => log.ActivityType == LeaseActivityType.TufeIncrease) + 1) <= lease.EndDate
            && (lease.BillingPeriod != BillingPeriod.Monthly
                || anchoredMonthly
                || lease.StartDate.AddYears(lease.ActivityLog.Count(log => log.ActivityType == LeaseActivityType.TufeIncrease) + 1).Day == 1
                || lease.EndDate.Year * 12 + lease.EndDate.Month
                    > lease.StartDate.AddYears(lease.ActivityLog.Count(log => log.ActivityType == LeaseActivityType.TufeIncrease) + 1).Year * 12
                        + lease.StartDate.AddYears(lease.ActivityLog.Count(log => log.ActivityType == LeaseActivityType.TufeIncrease) + 1).Month);

    public async Task<List<PendingTufeIncreaseDto>> GetPendingTufeIncreasesAsync(DateTime today, SpaceAccessScope scope, bool anchoredMonthly)
    {
        var rows = await ApplyScope(_dbSet.AsNoTracking().Where(PendingTufeIncrease(today, anchoredMonthly)), scope)
            .OrderBy(lease => lease.LeaseNo)
            .Select(lease => new
            {
                lease.Id,
                lease.LeaseNo,
                TenantName = lease.Tenant.Name,
                lease.StartDate,
                Applied = lease.ActivityLog.Count(log => log.ActivityType == LeaseActivityType.TufeIncrease)
            })
            .ToListAsync();
        return rows
            .Select(row => new PendingTufeIncreaseDto(row.Id, row.LeaseNo, row.TenantName, row.StartDate.AddYears(row.Applied + 1)))
            .ToList();
    }

    public Task<int> CountPendingTufeIncreasesAsync(DateTime today, SpaceAccessScope scope, bool anchoredMonthly)
        => ApplyScope(_dbSet.AsNoTracking().Where(PendingTufeIncrease(today, anchoredMonthly)), scope).CountAsync();

    public Task<int> GetTerminatedCountAsync(SpaceAccessScope scope)
        => ApplyScope(
                _dbSet.AsNoTracking().Where(lease => lease.Status == LeaseStatus.Terminated),
                scope)
            .CountAsync();

    public async Task<List<Lease>> GetAktiflerAsync()
        => await _dbSet
            .Include(s => s.Tenant)
            .Include(s => s.Areas).ThenInclude(area => area.Space)
            .Where(s => s.Status == LeaseStatus.Active)
            .OrderBy(s => s.Tenant.Name)
            .ToListAsync();

    public async Task<(int SpaceId, string SpacePath, int TenantCategoryId)?> GetSpaceAndCategoryAsync(int leaseId)
    {
        var info = await _dbSet.AsNoTracking()
            .Where(s => s.Id == leaseId)
            .Select(s => new
            {
                s.Tenant.TenantCategoryId,
                Area = s.Areas
                    .OrderBy(area => area.Id)
                    .Select(area => new { area.SpaceId, area.Space.Path })
                    .FirstOrDefault()
            })
            .FirstOrDefaultAsync();
        return info?.Area == null
            ? null
            : (info.Area.SpaceId, info.Area.Path, info.TenantCategoryId);
    }

    public async Task<Dictionary<int, (int SpaceId, string SpacePath, int TenantCategoryId)>> GetSpaceAndCategoriesAsync(
        IReadOnlyCollection<int> leaseIds)
    {
        var rows = await _dbSet.AsNoTracking()
            .Where(s => leaseIds.Contains(s.Id))
            .Select(s => new
            {
                s.Id,
                s.Tenant.TenantCategoryId,
                Area = s.Areas
                    .OrderBy(area => area.Id)
                    .Select(area => new { area.SpaceId, area.Space.Path })
                    .FirstOrDefault()
            })
            .ToListAsync();

        return rows
            .Where(row => row.Area != null)
            .ToDictionary(row => row.Id, row => (row.Area!.SpaceId, row.Area.Path, row.TenantCategoryId));
    }

    public async Task<List<LeaseDropdownDto>> GetActiveDropdownAsync(SpaceAccessScope scope)
    {
        var query = ApplyScope(
            _dbSet.AsNoTracking().Where(lease => lease.Status == LeaseStatus.Active),
            scope);

        return await query
            .OrderBy(s => s.Tenant.Name)
            .Select(s => new LeaseDropdownDto
            {
                Id = s.Id,
                TenantId = s.TenantId,
                TenantDisplayName = s.Tenant.DisplayName,
                Spaces = s.Areas
                    .OrderBy(area => area.Id)
                    .Select(area => new LeaseDropdownSpaceDto(area.SpaceId, area.SnapshotPath))
                    .ToList()
            })
            .ToListAsync();
    }

    public Task<List<LeaseSpaceOptionDto>> GetActiveLeaseSpacesByTenantIdAsync(
        int tenantId,
        SpaceAccessScope scope,
        CancellationToken ct = default)
        => LoadActiveLeaseSpacesAsync(tenantId, scope, areaLevelScope: false, ct);

    public Task<List<LeaseSpaceOptionDto>> GetActiveLeaseSpacesInScopeAsync(
        int tenantId,
        SpaceAccessScope scope,
        CancellationToken ct = default)
        => LoadActiveLeaseSpacesAsync(tenantId, scope, areaLevelScope: true, ct);

    private async Task<List<LeaseSpaceOptionDto>> LoadActiveLeaseSpacesAsync(
        int tenantId,
        SpaceAccessScope scope,
        bool areaLevelScope,
        CancellationToken ct)
    {
        var active = _dbSet.AsNoTracking().Where(s => s.TenantId == tenantId && s.Status == LeaseStatus.Active);
        var query = areaLevelScope ? LeaseScopeQueries.ApplyAnyAreaScope(active, scope) : ApplyScope(active, scope);
        var areas = query.SelectMany(s => s.Areas);
        if (areaLevelScope && !scope.HasGlobalAccess)
        {
            var roots = scope.RootPaths.ToList();
            areas = areas.Where(area => roots.Any(root => area.Space.Path.StartsWith(root)));
        }

        var rows = await areas
            .Select(area => new
            {
                Id = area.SpaceId,
                area.Space.Name,
                area.Space.Area,
                area.Space.Path
            })
            .Distinct()
            .ToListAsync(ct);

        var names = await LoadAncestorNamesAsync(rows.Select(row => row.Path));
        return rows
            .Select(row => new LeaseSpaceOptionDto(row.Id, row.Name, BuildNamePath(row.Path, row.Name, names), row.Area))
            .OrderBy(option => option.NamePath, StringComparer.CurrentCulture)
            .ToList();
    }

    public async Task<List<TenantLeaseAreaPathsDto>> GetTenantLeaseCoverageAsync(int tenantId, SpaceAccessScope scope)
    {
        var rows = await ApplyScope(
                _dbSet.AsNoTracking().Where(lease => lease.TenantId == tenantId && lease.Areas.Count() > 1),
                scope)
            .OrderBy(lease => lease.LeaseNo)
            .Select(lease => new { lease.LeaseNo, AreaPaths = lease.Areas.Select(area => area.Space.Path).ToList() })
            .ToListAsync();
        return rows.Select(row => new TenantLeaseAreaPathsDto(row.LeaseNo, row.AreaPaths)).ToList();
    }

    public Task<bool> IsTenantInScopeAsync(int tenantId, SpaceAccessScope scope)
        => scope.HasGlobalAccess
            ? ctx.Tenants.AsNoTracking().AnyAsync(tenant => tenant.Id == tenantId)
            : LeaseScopeQueries.ApplyAnyAreaScope(_dbSet.AsNoTracking().Where(lease => lease.TenantId == tenantId), scope).AnyAsync();

    public async Task<LeaseSpaceContextDto?> GetSpaceContextAsync(int spaceId)
    {
        var row = await ctx.Spaces.AsNoTracking()
            .Where(space => space.Id == spaceId)
            .Select(space => new
            {
                space.Id,
                space.Code,
                space.Name,
                TypeName = space.SpaceType.Name,
                space.Usage,
                space.Area,
                space.Path,
                space.IsActive
            })
            .FirstOrDefaultAsync();
        if (row == null) return null;

        var names = await LoadAncestorNamesAsync([row.Path]);
        return new LeaseSpaceContextDto(
            row.Id,
            row.Code,
            row.Name,
            row.TypeName,
            row.Usage,
            row.Area,
            row.Path,
            BuildNamePath(row.Path, row.Name, names),
            row.IsActive);
    }

    public async Task<IReadOnlyList<LeaseSpaceRootDto>> GetSpaceTreeRootsAsync(SpaceAccessScope scope)
    {
        var query = ctx.Spaces.AsNoTracking().Where(space => space.IsActive);
        if (scope.HasGlobalAccess)
        {
            var globalRoots = await query
                .Where(space => space.ParentId == null)
                .OrderBy(space => space.SortOrder).ThenBy(space => space.Name)
                .Select(space => new LeaseSpaceRootDto(space.Id, space.Name))
                .ToListAsync();
            return globalRoots;
        }

        var scopePaths = scope.RootPaths
            .Where(path => !string.IsNullOrEmpty(path))
            .Select(path => path.EndsWith('/') ? path : path + "/")
            .Distinct()
            .ToList();
        if (scopePaths.Count == 0) return [];

        var rows = await query
            .Where(space => scopePaths.Contains(space.Path))
            .OrderBy(space => space.Path)
            .Select(space => new { space.Id, space.Name, space.Path })
            .ToListAsync();
        return rows
            .Where(row => !rows.Any(other =>
                other.Id != row.Id && SpaceTreePolicy.IsAncestorOrSelf(other.Path, row.Path)))
            .OrderBy(row => row.Name, StringComparer.CurrentCulture)
            .Select(row => new LeaseSpaceRootDto(row.Id, row.Name))
            .ToList();
    }

    public async Task<IReadOnlyList<LeaseSpaceTreeRow>> GetSpaceTreeRowsAsync(int rootId, SpaceAccessScope scope)
    {
        var rootPath = await ctx.Spaces.AsNoTracking()
            .Where(space => space.Id == rootId && space.IsActive)
            .Select(space => space.Path)
            .FirstOrDefaultAsync();
        if (rootPath == null || !scope.Includes(rootPath)) return [];

        var rows = await ctx.Spaces.AsNoTracking()
            .Where(space => space.IsActive && space.Path.StartsWith(rootPath))
            .Select(space => new
            {
                space.Id,
                space.ParentId,
                space.Name,
                space.Path,
                space.Area,
                space.Usage,
                space.SortOrder
            })
            .ToListAsync();
        var names = await LoadAncestorNamesAsync(rows.Select(row => row.Path));

        return rows
            .Select(row => new LeaseSpaceTreeRow(
                row.Id,
                row.ParentId,
                row.Name,
                BuildNamePath(row.Path, row.Name, names),
                row.Path,
                row.Area,
                row.Usage,
                row.SortOrder))
            .ToList();
    }

    public async Task<List<LeaseSpaceOptionDto>> GetSpaceOptionsByIdsAsync(
        IReadOnlyCollection<int> ids,
        SpaceAccessScope scope)
    {
        if (ids.Count == 0) return [];

        var rows = (await ctx.Spaces.AsNoTracking()
                .Where(space => ids.Contains(space.Id))
                .Select(space => new { space.Id, space.Name, space.Path, space.Area })
                .ToListAsync())
            .Where(row => scope.Includes(row.Path))
            .ToList();
        var names = await LoadAncestorNamesAsync(rows.Select(row => row.Path));

        return rows
            .Select(row => new LeaseSpaceOptionDto(
                row.Id, row.Name, BuildNamePath(row.Path, row.Name, names), row.Area))
            .OrderBy(option => option.NamePath, StringComparer.CurrentCulture)
            .ToList();
    }

    private async Task<Dictionary<int, string>> LoadAncestorNamesAsync(IEnumerable<string> paths)
    {
        var ids = paths
            .SelectMany(SpaceTreePolicy.GetAncestorIds)
            .Distinct()
            .ToList();
        if (ids.Count == 0) return [];

        return await ctx.Spaces.AsNoTracking()
            .Where(space => ids.Contains(space.Id))
            .ToDictionaryAsync(space => space.Id, space => space.Name);
    }

    private static string BuildNamePath(string path, string ownName, IReadOnlyDictionary<int, string> ancestorNames)
        => string.Join(
            NamePathSeparator,
            SpaceTreePolicy.GetAncestorIds(path)
                .Where(ancestorNames.ContainsKey)
                .Select(id => ancestorNames[id])
                .Append(ownName));

    public async Task<IReadOnlyList<OccupancyRecord>> GetLeaseOccupancyAsync(
        IReadOnlyCollection<string> paths,
        DateTime from,
        DateTime to)
    {
        var ancestorIds = paths.SelectMany(SpaceTreePolicy.GetAncestorIds).Distinct().ToList();
        var fromDate = from.Date;
        var toDate = to.Date;

        var rows = await ctx.LeaseAreas.AsNoTracking()
            .Where(area => !area.IsDeleted
                && !area.Lease.IsDeleted
                && (ancestorIds.Contains(area.SpaceId) || paths.Any(path => area.Space.Path.StartsWith(path)))
                && (area.Lease.Status == LeaseStatus.Active
                    || area.Lease.Status == LeaseStatus.Draft
                    || area.Lease.Status == LeaseStatus.RevisionRequested
                    || area.Lease.Status == LeaseStatus.Ended
                    || area.Lease.Status == LeaseStatus.Terminated)
                && area.Lease.StartDate.Date <= toDate)
            .Select(area => new
            {
                area.LeaseId,
                area.SpaceId,
                area.Space.Path,
                area.Lease.TenantId,
                area.Lease.LeaseGroupId,
                area.Lease.Status,
                area.Lease.StartDate,
                area.Lease.EndDate,
                area.Lease.TerminationDate
            })
            .OrderBy(row => row.LeaseId)
            .ToListAsync();

        var records = new List<OccupancyRecord>();
        foreach (var row in rows)
        {
            var range = SpaceOccupancyPolicy.LeaseHoldRange(
                row.Status, row.StartDate, row.EndDate, row.TerminationDate);
            if (range is not { } hold || hold.From > toDate || hold.To < fromDate) continue;

            records.Add(new OccupancyRecord(
                OccupancyKind.Lease,
                row.LeaseId,
                row.SpaceId,
                row.Path,
                row.TenantId,
                row.LeaseGroupId,
                hold.From,
                hold.To));
        }

        return records;
    }

    public async Task<IReadOnlyList<string>> GetSpacePathsByLeaseAsync(int leaseId, SpaceAccessScope scope)
        => await ApplyScope(_dbSet.AsNoTracking().Where(lease => lease.Id == leaseId), scope)
            .SelectMany(lease => lease.Areas.Select(area => area.Space.Path))
            .Distinct()
            .ToListAsync();

    public async Task<IReadOnlyList<(int LeaseId, int TenantId, LeaseStatus Status)>> GetGroupMembersAsync(int groupId)
    {
        var rows = await _dbSet.AsNoTracking()
            .Where(lease => lease.LeaseGroupId == groupId && !lease.IsDeleted)
            .Select(lease => new { lease.Id, lease.TenantId, lease.Status })
            .ToListAsync();
        return rows.Select(row => (row.Id, row.TenantId, row.Status)).ToList();
    }

    public Task<byte[]?> GetGroupRowVersionAsync(int groupId)
        => ctx.LeaseGroups.AsNoTracking()
            .Where(group => group.Id == groupId && !group.IsDeleted)
            .Select(group => (byte[]?)group.RowVersion)
            .FirstOrDefaultAsync();

    public Task TouchGroupAsync(int groupId)
        => _ctx.Set<LeaseGroup>()
            .Where(group => group.Id == groupId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(group => group.UpdatedAt, clock.Now));

    public async Task<(LeaseStatus Status, byte[] RowVersion)?> GetDecisionStateAsync(int leaseId)
    {
        var row = await _dbSet.AsNoTracking()
            .Where(lease => lease.Id == leaseId && !lease.IsDeleted)
            .Select(lease => new { lease.Status, lease.RowVersion })
            .FirstOrDefaultAsync();
        return row == null ? null : (row.Status, row.RowVersion);
    }

    public async Task<IReadOnlyList<string>> GetSpacePathsByGroupAsync(int groupId, SpaceAccessScope scope)
        => await LeaseScopeQueries.ApplyAnyAreaScope(_dbSet.AsNoTracking().Where(lease => lease.LeaseGroupId == groupId), scope)
            .SelectMany(lease => lease.Areas.Select(area => area.Space.Path))
            .Distinct()
            .ToListAsync();

    public async Task<LeaseDraftEditDto?> GetDraftForEditAsync(int leaseId, SpaceAccessScope scope)
    {
        var query = ApplyScope(
            _dbSet.AsNoTracking().Where(lease =>
                lease.Id == leaseId
                && (lease.Status == LeaseStatus.Draft
                    || lease.Status == LeaseStatus.RevisionRequested)),
            scope);

        var draft = await query.Select(lease => new LeaseDraftEditDto
        {
            LeaseId = lease.Id,
            LeaseNo = lease.LeaseNo,
            TenantId = lease.TenantId,
            Areas = lease.Areas
                .OrderBy(area => area.Id)
                .Select(area => new LeaseDraftAreaDto(
                    area.SpaceId,
                    area.SnapshotPath,
                    area.SnapshotTypeName,
                    area.SnapshotUsage,
                    area.SnapshotArea,
                    area.RentedArea))
                .ToList(),
            StartDate = lease.StartDate,
            EndDate = lease.EndDate,
            PaymentGraceDays = lease.PaymentGraceDays,
            Description = lease.Description,
            IsRentFree = lease.IsRentFree,
            BillingPeriod = lease.BillingPeriod,
            IsTufeIncreaseEnabled = lease.IsTufeIncreaseEnabled,
            PerformanceBondAmount = lease.PerformanceBondAmount,
            Status = lease.Status,
            RowVersion = lease.RowVersion,
            OwnerUserId = lease.CreatedBy,
            CreatedAt = lease.CreatedAt,
            UpdatedAt = lease.UpdatedAt,
            RateOverrides = lease.LeaseRates
                .Where(rate => rate.Source == LeaseRateSource.LeaseSpecific
                    && rate.CalculationMethod != null && rate.UnitValue != null && rate.KdvRate != null
                    && rate.LeaseAreaId == lease.LeaseRates
                        .Where(other => other.ChargeTypeId == rate.ChargeTypeId
                            && other.Source == LeaseRateSource.LeaseSpecific && other.UnitValue != null)
                        .Min(other => other.LeaseAreaId)
                    && rate.EffectiveFrom == lease.LeaseRates
                        .Where(other => other.ChargeTypeId == rate.ChargeTypeId && other.LeaseAreaId == rate.LeaseAreaId
                            && other.Source == LeaseRateSource.LeaseSpecific && other.UnitValue != null)
                        .Max(other => other.EffectiveFrom))
                .OrderBy(rate => rate.ChargeType.Name)
                .Select(rate => new LeaseRateDto
                {
                    Id = rate.Id,
                    ChargeTypeId = rate.ChargeTypeId,
                    ChargeTypeCode = rate.ChargeType.Code,
                    ChargeTypeName = rate.ChargeType.Name,
                    ChargeTypeBehavior = rate.ChargeType.Behavior,
                    UnitValue = rate.UnitValue!.Value,
                    CalculationMethod = rate.CalculationMethod!.Value,
                    VatRate = rate.KdvRate!.Value
                })
                .ToList()
        }).FirstOrDefaultAsync();

        if (draft == null) return null;

        draft.OwnerDisplayName = await _ctx.Users
            .AsNoTracking()
            .Where(user => user.Id == draft.OwnerUserId)
            .Select(user => user.AdSoyad ?? user.UserName ?? user.Email ?? user.Id)
            .FirstOrDefaultAsync() ?? draft.OwnerUserId;
        draft.LatestRevision = await _ctx.SozlesmeIncelemeGecmisleri
            .AsNoTracking()
            .Where(history => history.LeaseId == leaseId
                && history.ActionType == LeaseReviewActionType.RevisionRequested)
            .OrderByDescending(history => history.ActionDate)
            .ThenByDescending(history => history.Id)
            .Select(history => new LeaseReviewHistoryDto(
                history.Id,
                history.ActionType,
                history.FromStatus,
                history.ToStatus,
                history.Explanation,
                history.ActorUser.AdSoyad
                    ?? history.ActorUser.UserName
                    ?? history.ActorUser.Email
                    ?? history.ActorUserId,
                history.ActionDate))
            .FirstOrDefaultAsync();

        return draft;
    }

    public Task<Lease?> GetForDecisionAsync(int leaseId, SpaceAccessScope scope)
        => ApplyScope(
                _dbSet
                    .Include(lease => lease.Areas)
                    .Where(lease => lease.Id == leaseId
                        && (lease.Status == LeaseStatus.Draft
                            || lease.Status == LeaseStatus.RevisionRequested)),
                scope)
            .FirstOrDefaultAsync();

    public Task<Lease?> GetWithAreasAsync(int leaseId)
        => _dbSet.Include(lease => lease.Areas).FirstOrDefaultAsync(lease => lease.Id == leaseId);

    public Task<bool> HasOpenApplicationForSpaceAsync(
        int spaceId,
        int? excludedLeaseId = null,
        int? excludedLeaseGroupId = null)
        => _dbSet.AsNoTracking().AnyAsync(lease =>
            lease.Areas.Any(area => area.SpaceId == spaceId)
            && (!excludedLeaseId.HasValue || lease.Id != excludedLeaseId.Value)
            && (!excludedLeaseGroupId.HasValue || lease.LeaseGroupId != excludedLeaseGroupId.Value)
            && (lease.Status == LeaseStatus.Draft
                || lease.Status == LeaseStatus.RevisionRequested));

    public Task<bool> AnyMonthlyAsync(CancellationToken cancellationToken = default)
        => _ctx.Leases.IgnoreQueryFilters()
            .AnyAsync(lease => !lease.IsDeleted && lease.BillingPeriod == BillingPeriod.Monthly, cancellationToken);

    public Task<bool> HasChargesAsync(int leaseId)
        => _ctx.Charges.AsNoTracking().AnyAsync(charge => charge.LeaseId == leaseId);

    public Task<bool> HasUnsettledChargesAsync(int leaseId)
        => _ctx.Charges.AsNoTracking().AnyAsync(charge =>
            charge.LeaseId == leaseId
            && charge.Status != ChargeStatus.Paid
            && charge.Status != ChargeStatus.Cancelled);

    public Task<bool> HasCreationActivityAsync(int leaseId)
        => _ctx.SozlesmeIslemGecmisleri.AsNoTracking().AnyAsync(activity =>
            activity.LeaseId == leaseId
            && activity.ActivityType == LeaseActivityType.Creation);

    public Task<Lease?> GetDeletedApplicationForAuditAsync(int leaseId)
        => _dbSet.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(lease =>
            lease.Id == leaseId
            && lease.IsDeleted
            && (lease.Status == LeaseStatus.Draft
                || lease.Status == LeaseStatus.RevisionRequested));

    public Task<List<int>> GetExpiredActiveLeaseIdsAsync(DateTime today, int batchSize)
        => _dbSet.AsNoTracking()
            .Where(lease => !lease.IsDeleted
                && lease.Status == LeaseStatus.Active
                && lease.EndDate.Date < today.Date)
            .OrderBy(lease => lease.Id)
            .Select(lease => lease.Id)
            .Take(batchSize)
            .ToListAsync();

    public Task<Lease?> GetForExpirationAsync(int leaseId)
        => _dbSet.FirstOrDefaultAsync(lease => lease.Id == leaseId && !lease.IsDeleted);

    public Task<Lease?> GetWithActivityLogAsync(int leaseId)
        => _dbSet
            .Include(lease => lease.ActivityLog)
            .Include(lease => lease.Areas).ThenInclude(area => area.Space)
            .FirstOrDefaultAsync(lease => lease.Id == leaseId);

    public async Task<LeaseOwnerContextDto?> GetDocumentOwnerContextAsync(
        int leaseId,
        bool tenantPortalOnly = false)
    {
        var context = await _dbSet
            .AsNoTracking()
            .Where(lease => lease.Id == leaseId
                && (!tenantPortalOnly || TenantVisibleStatuses.Contains(lease.Status)))
            .Select(lease => new
            {
                lease.TenantId,
                SpacePaths = lease.Areas.Select(area => area.Space.Path).ToList()
            })
            .FirstOrDefaultAsync();

        return context == null
            ? null
            : new LeaseOwnerContextDto(context.TenantId, context.SpacePaths);
    }

    public async Task<LeaseDraftUploadContextDto?> GetDraftUploadContextAsync(int leaseId)
    {
        var context = await _dbSet
            .AsNoTracking()
            .Where(lease => lease.Id == leaseId
                && (lease.Status == LeaseStatus.Draft
                    || lease.Status == LeaseStatus.RevisionRequested))
            .Select(lease => new
            {
                lease.CreatedBy,
                lease.TenantId,
                lease.Status,
                SpacePaths = lease.Areas.Select(area => area.Space.Path).ToList()
            })
            .FirstOrDefaultAsync();

        return context == null
            ? null
            : new LeaseDraftUploadContextDto(context.CreatedBy, context.TenantId, context.SpacePaths, context.Status);
    }

    public async Task<LeasePricingIdentityDto?> GetPricingIdentityAsync(int leaseId)
    {
        var identity = await _dbSet
            .AsNoTracking()
            .Where(lease => lease.Id == leaseId)
            .Select(lease => new
            {
                lease.TenantId,
                SpaceId = lease.Areas
                    .OrderBy(area => area.Id)
                    .Select(area => (int?)area.SpaceId)
                    .FirstOrDefault()
            })
            .FirstOrDefaultAsync();

        return identity == null
            ? null
            : new LeasePricingIdentityDto(identity.SpaceId ?? 0, identity.TenantId);
    }

    public Task<List<string>> GetExistingLeaseNosAsync()
        => _dbSet
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(lease => lease.LeaseNo)
            .ToListAsync();

    public async Task<List<FrozenAreaPricingInfo>> GetAreaPricingInfosAsync(IReadOnlyCollection<int> leaseIds)
    {
        var ids = leaseIds.ToList();
        return await ctx.LeaseAreas
            .AsNoTracking()
            .Where(area => ids.Contains(area.LeaseId))
            .Select(area => new FrozenAreaPricingInfo(
                area.LeaseId,
                area.Id,
                area.Space.Area,
                area.RentedArea,
                area.Lease.StartDate,
                area.SpaceId,
                area.Lease.LeaseGroupId != null,
                area.Lease.BillingPeriod))
            .ToListAsync();
    }

    public async Task ReplaceLeaseAreasAsync(
        int leaseId,
        IReadOnlyCollection<(LeaseSpaceContextDto Space, decimal RentedArea)> areas)
    {
        var existing = await ctx.LeaseAreas.Where(area => area.LeaseId == leaseId).ToListAsync();
        var targetSpaceIds = areas.Select(item => item.Space.SpaceId).ToHashSet();
        var removedAreas = existing.Where(area => !targetSpaceIds.Contains(area.SpaceId)).ToList();
        if (removedAreas.Count > 0)
        {
            var removedAreaIds = removedAreas.Select(area => area.Id).ToList();
            var removedRates = await ctx.SozlesmeTarifeler
                .Where(rate => removedAreaIds.Contains(rate.LeaseAreaId))
                .ToListAsync();
            if (removedRates.Any(rate => rate.FrozenAt != null))
                throw new BusinessException(
                    "Dondurulmuş tarifesi olan alan sözleşmeden çıkarılamaz.",
                    ErrorType.Conflict,
                    "Lease.FrozenRateAreaRemoval");
            ctx.SozlesmeTarifeler.RemoveRange(removedRates);
        }
        foreach (var removed in removedAreas)
            ctx.LeaseAreas.Remove(removed);

        foreach (var (space, rentedArea) in areas)
        {
            var row = existing.FirstOrDefault(area => area.SpaceId == space.SpaceId);
            if (row == null)
            {
                row = new LeaseArea { LeaseId = leaseId, SpaceId = space.SpaceId };
                ctx.LeaseAreas.Add(row);
            }

            row.RentedArea = rentedArea;
            row.SnapshotCode = space.Code;
            row.SnapshotName = space.Name;
            row.SnapshotTypeName = space.TypeName;
            row.SnapshotUsage = space.Usage;
            row.SnapshotArea = space.Area;
            row.SnapshotPath = space.NamePath;
        }
    }

    private static IQueryable<Lease> ApplyScope(IQueryable<Lease> query, SpaceAccessScope scope)
        => LeaseScopeQueries.ApplyAllAreasScope(query, scope);
}
