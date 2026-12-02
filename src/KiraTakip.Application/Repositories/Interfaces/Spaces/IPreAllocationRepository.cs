using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Common;

namespace KiraTakip.Repositories.Interfaces.Spaces;

public interface IPreAllocationRepository : IRepositoryBase<PreAllocation>
{
    Task<IReadOnlyList<PreAllocation>> GetActiveByTenantsAsync(IReadOnlyCollection<int> tenantIds, DateTime now);
    Task<IReadOnlyList<OccupancyRecord>> GetActiveOverlappingAsync(
        IReadOnlyCollection<string> paths, DateTime from, DateTime to, DateTime now);
    Task<IReadOnlyList<OccupancyRecord>> GetActiveByPathsAsync(IReadOnlyCollection<string> paths, DateTime now);
    Task<IReadOnlyList<int>> GetExpiredCandidateIdsAsync(DateTime now, int batchSize);
    Task<PreAllocationHint?> GetHintAsync(int id);
    Task<PagedResult<PreAllocationDto>> GetPagedAsync(
        TableQuery query, PreAllocationFilter filter, DateTime now, SpaceAccessScope scope);
    Task<PreAllocationDto?> GetDetailAsync(int id, SpaceAccessScope scope);
    Task<List<SpaceOptionDto>> GetCreatableSpacesAsync(SpaceAccessScope scope);
    Task<int> TryChangeStatusAsync(
        IReadOnlyCollection<int> ids,
        PreAllocationStatus newStatus,
        int? leaseId,
        string? reason,
        DateTime changedAt,
        string? changedBy);
}
