using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Common;
using KiraTakip.Repositories.Interfaces.Spaces;
using Microsoft.EntityFrameworkCore;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Repositories.Spaces;

public class PreAllocationRepository(ApplicationDbContext ctx, IBusinessClock clock)
    : RepositoryBase<PreAllocation>(ctx), IPreAllocationRepository
{
    private const string SystemUserId = "system";

    public async Task<IReadOnlyList<PreAllocation>> GetActiveByTenantsAsync(IReadOnlyCollection<int> tenantIds, DateTime now)
        => await _dbSet
            .Include(p => p.Space)
            .Where(p => tenantIds.Contains(p.TenantId) && p.Status == PreAllocationStatus.Active && now < p.HoldUntil)
            .OrderBy(p => p.Id)
            .ToListAsync();

    public async Task<IReadOnlyList<OccupancyRecord>> GetActiveOverlappingAsync(
        IReadOnlyCollection<string> paths, DateTime from, DateTime to, DateTime now)
    {
        var ancestorIds = paths.SelectMany(SpaceTreePolicy.GetAncestorIds).Distinct().ToList();
        var fromDate = from.Date;
        var toDate = to.Date;

        var rows = await _dbSet.AsNoTracking()
            .Where(p => p.Status == PreAllocationStatus.Active && now < p.HoldUntil
                        && p.StartDate <= toDate && p.EndDate >= fromDate
                        && (ancestorIds.Contains(p.SpaceId) || paths.Any(x => p.Space.Path.StartsWith(x))))
            .OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.SpaceId, p.Space.Path, p.TenantId, p.StartDate, p.EndDate })
            .ToListAsync();

        return rows
            .Select(r => new OccupancyRecord(
                OccupancyKind.PreAllocation, r.Id, r.SpaceId, r.Path, r.TenantId, null, r.StartDate, r.EndDate))
            .ToList();
    }

    public async Task<IReadOnlyList<OccupancyRecord>> GetActiveByPathsAsync(IReadOnlyCollection<string> paths, DateTime now)
    {
        var ancestorIds = paths.SelectMany(SpaceTreePolicy.GetAncestorIds).Distinct().ToList();

        var rows = await _dbSet.AsNoTracking()
            .Where(p => p.Status == PreAllocationStatus.Active && now < p.HoldUntil
                        && (ancestorIds.Contains(p.SpaceId) || paths.Any(x => p.Space.Path.StartsWith(x))))
            .OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.SpaceId, p.Space.Path, p.TenantId, p.StartDate, p.EndDate })
            .ToListAsync();

        return rows
            .Select(r => new OccupancyRecord(
                OccupancyKind.PreAllocation, r.Id, r.SpaceId, r.Path, r.TenantId, null, r.StartDate, r.EndDate))
            .ToList();
    }

    public async Task<IReadOnlyList<int>> GetExpiredCandidateIdsAsync(DateTime now, int batchSize)
        => await _dbSet.AsNoTracking()
            .Where(p => p.Status == PreAllocationStatus.Active && p.HoldUntil <= now)
            .OrderBy(p => p.HoldUntil).ThenBy(p => p.Id)
            .Select(p => p.Id)
            .Take(batchSize)
            .ToListAsync();

    public Task<PreAllocationHint?> GetHintAsync(int id)
        => _dbSet.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new PreAllocationHint(p.Id, p.TenantId, p.SpaceId, p.Space.Path, p.Status, p.HoldUntil))
            .FirstOrDefaultAsync();

    public Task<PagedResult<PreAllocationDto>> GetPagedAsync(
        TableQuery query, PreAllocationFilter filter, DateTime now, SpaceAccessScope scope)
    {
        var source = ApplyScope(_dbSet.AsNoTracking(), scope);

        if (filter.TenantId is int tenantId)
            source = source.Where(p => p.TenantId == tenantId);
        if (filter.SpaceRootId is int rootId)
        {
            var segment = $"/{rootId}/";
            source = source.Where(p => p.Space.Path.Contains(segment));
        }
        if (filter.Status is PreAllocationDisplayStatus status)
            source = ApplyDisplayStatus(source, status, now);

        return PagedQuery.CreateAsync(
            source,
            ToDto(source.OrderByDescending(p => p.Id)),
            query);
    }

    public Task<PreAllocationDto?> GetDetailAsync(int id, SpaceAccessScope scope)
        => ToDto(ApplyScope(_dbSet.AsNoTracking(), scope).Where(p => p.Id == id)).FirstOrDefaultAsync();

    public async Task<List<SpaceOptionDto>> GetCreatableSpacesAsync(SpaceAccessScope scope)
    {
        var roots = scope.RootPaths.ToList();
        var scoped = ctx.Spaces.AsNoTracking()
            .Where(space => scope.HasGlobalAccess || roots.Any(root => space.Path.StartsWith(root)));

        var rows = await scoped
            .Where(space => space.IsActive && space.Usage == SpaceUsage.Rentable
                            && space.IsPreAllocatable && !space.IsShared)
            .Select(space => new { space.Id, space.Name, space.Path })
            .ToListAsync();

        var ancestorIds = rows.SelectMany(row => SpaceTreePolicy.GetAncestorIds(row.Path)).Distinct().ToList();
        var names = await scoped
            .Where(space => ancestorIds.Contains(space.Id))
            .Select(space => new { space.Id, space.Name })
            .ToDictionaryAsync(space => space.Id, space => space.Name);

        return rows
            .Select(row => new SpaceOptionDto(
                row.Id,
                row.Name,
                string.Join(" / ", SpaceTreePolicy.GetAncestorIds(row.Path)
                    .Where(names.ContainsKey)
                    .Select(id => names[id])
                    .Append(row.Name)),
                row.Path))
            .OrderBy(option => option.NamePath, StringComparer.CurrentCulture)
            .ToList();
    }

    private static IQueryable<PreAllocation> ApplyScope(IQueryable<PreAllocation> query, SpaceAccessScope scope)
    {
        if (scope.HasGlobalAccess)
            return query;

        var roots = scope.RootPaths.ToList();
        return query.Where(p => roots.Any(root => p.Space.Path.StartsWith(root)));
    }

    private static IQueryable<PreAllocation> ApplyDisplayStatus(
        IQueryable<PreAllocation> query, PreAllocationDisplayStatus status, DateTime now)
        => status switch
        {
            PreAllocationDisplayStatus.Active
                => query.Where(p => p.Status == PreAllocationStatus.Active && now < p.HoldUntil),
            PreAllocationDisplayStatus.HoldElapsed
                => query.Where(p => p.Status == PreAllocationStatus.Active && now >= p.HoldUntil),
            PreAllocationDisplayStatus.Converted => query.Where(p => p.Status == PreAllocationStatus.Converted),
            PreAllocationDisplayStatus.Removed => query.Where(p => p.Status == PreAllocationStatus.Removed),
            PreAllocationDisplayStatus.Expired => query.Where(p => p.Status == PreAllocationStatus.Expired),
            PreAllocationDisplayStatus.Cancelled => query.Where(p => p.Status == PreAllocationStatus.Cancelled),
            _ => query
        };

    private static IQueryable<PreAllocationDto> ToDto(IQueryable<PreAllocation> query)
        => query.Select(p => new PreAllocationDto
        {
            Id = p.Id,
            SpaceId = p.SpaceId,
            SpaceCode = p.Space.Code,
            SpaceName = p.Space.Name,
            TenantId = p.TenantId,
            TenantName = p.Tenant.Name,
            StartDate = p.StartDate,
            EndDate = p.EndDate,
            HoldUntil = p.HoldUntil,
            Status = p.Status,
            LeaseId = p.LeaseId,
            StatusReason = p.StatusReason,
            StatusChangedAt = p.StatusChangedAt,
            StatusChangedBy = p.StatusChangedBy,
            CreatedAt = p.CreatedAt
        });

    public Task<int> TryChangeStatusAsync(
        IReadOnlyCollection<int> ids,
        PreAllocationStatus newStatus,
        int? leaseId,
        string? reason,
        DateTime changedAt,
        string? changedBy)
    {
        var updatedAt = clock.Now;
        var updatedBy = changedBy ?? SystemUserId;
        return _dbSet
            .Where(p => ids.Contains(p.Id) && p.Status == PreAllocationStatus.Active && !p.IsDeleted)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, newStatus)
                .SetProperty(p => p.LeaseId, leaseId)
                .SetProperty(p => p.StatusReason, reason)
                .SetProperty(p => p.StatusChangedAt, changedAt)
                .SetProperty(p => p.StatusChangedBy, changedBy)
                .SetProperty(p => p.UpdatedAt, updatedAt)
                .SetProperty(p => p.UpdatedBy, updatedBy));
    }
}
