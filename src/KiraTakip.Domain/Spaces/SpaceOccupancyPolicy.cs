using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Spaces;

public enum OccupancyKind
{
    Lease = 1,
    PreAllocation = 2
}

public sealed record OccupancyRecord(
    OccupancyKind Kind,
    int Id,
    int SpaceId,
    string SpacePath,
    int TenantId,
    int? LeaseGroupId,
    DateTime From,
    DateTime To);

public sealed record OccupancyExclusions(
    IReadOnlyCollection<int>? PreAllocationIds = null,
    int? LeaseId = null,
    int? LeaseGroupId = null)
{
    public static OccupancyExclusions None { get; } = new();
}

public enum SpaceOccupancyState
{
    Empty = 0,
    PreAllocated = 1,
    PartiallyOccupied = 2,
    Occupied = 3
}

public static class SpaceOccupancyPolicy
{
    public static SpaceOccupancyState DetermineState(
        int id,
        IReadOnlyList<(int Id, string Path, SpaceUsage Usage, bool IsActive)> nodes,
        IReadOnlyList<OccupancyRecord> records,
        DateTime today,
        DateTime now)
        => DetermineStates(nodes, records, today, now)[id];

    public static IReadOnlyDictionary<int, SpaceOccupancyState> DetermineStates(
        IReadOnlyList<(int Id, string Path, SpaceUsage Usage, bool IsActive)> nodes,
        IReadOnlyList<OccupancyRecord> records,
        DateTime today,
        DateTime now)
    {
        var day = today.Date;
        var leasePaths = new HashSet<string>(StringComparer.Ordinal);
        var preAllocationPaths = new HashSet<string>(StringComparer.Ordinal);
        var descendantRecordPaths = new HashSet<string>(StringComparer.Ordinal);

        foreach (var record in records)
        {
            if (record.Kind == OccupancyKind.Lease)
            {
                if (record.From.Date > day || record.To.Date < day)
                    continue;
                leasePaths.Add(record.SpacePath);
            }
            else
            {
                preAllocationPaths.Add(record.SpacePath);
            }

            foreach (var prefix in GetStrictPrefixes(record.SpacePath))
                descendantRecordPaths.Add(prefix);
        }

        var byPath = nodes.ToDictionary(n => n.Path, StringComparer.Ordinal);
        var rentableDescendants = nodes.ToDictionary(n => n.Id, _ => 0);
        var occupiedRentableDescendants = nodes.ToDictionary(n => n.Id, _ => 0);
        var states = new Dictionary<int, SpaceOccupancyState>(nodes.Count);

        foreach (var node in nodes.OrderByDescending(n => n.Path.Count(c => c == '/')))
        {
            var state = ResolveState(
                node, leasePaths, preAllocationPaths, descendantRecordPaths,
                rentableDescendants[node.Id], occupiedRentableDescendants[node.Id]);
            states[node.Id] = state;

            if (!byPath.TryGetValue(GetParentPath(node.Path), out var parent))
                continue;

            var isRentable = node.IsActive && node.Usage == SpaceUsage.Rentable;
            rentableDescendants[parent.Id] += rentableDescendants[node.Id] + (isRentable ? 1 : 0);
            occupiedRentableDescendants[parent.Id] += occupiedRentableDescendants[node.Id]
                + (isRentable && state == SpaceOccupancyState.Occupied ? 1 : 0);
        }

        return states;
    }

    public static bool IsCountedRentableUnit(bool isActive, SpaceUsage usage, bool hasActiveRentableDescendant)
        => isActive && usage == SpaceUsage.Rentable && !hasActiveRentableDescendant;

    public static HashSet<int> GetIdsWithActiveRentableDescendant(
        IEnumerable<(int Id, int? ParentId, SpaceUsage Usage, bool IsActive)> nodes)
    {
        var list = nodes.ToList();
        var parentById = list.ToDictionary(n => n.Id, n => n.ParentId);
        var result = new HashSet<int>();
        foreach (var node in list.Where(n => n.IsActive && n.Usage == SpaceUsage.Rentable))
        {
            var parent = node.ParentId;
            while (parent is int id && parentById.ContainsKey(id) && result.Add(id))
                parent = parentById[id];
        }
        return result;
    }

    private static SpaceOccupancyState ResolveState(
        (int Id, string Path, SpaceUsage Usage, bool IsActive) node,
        HashSet<string> leasePaths,
        HashSet<string> preAllocationPaths,
        HashSet<string> descendantRecordPaths,
        int rentableDescendants,
        int occupiedRentableDescendants)
    {
        if (HasSelfOrAncestor(node.Path, leasePaths))
            return SpaceOccupancyState.Occupied;
        if (HasSelfOrAncestor(node.Path, preAllocationPaths))
            return SpaceOccupancyState.PreAllocated;
        if (rentableDescendants > 0 && rentableDescendants == occupiedRentableDescendants)
            return SpaceOccupancyState.Occupied;
        return descendantRecordPaths.Contains(node.Path)
            ? SpaceOccupancyState.PartiallyOccupied
            : SpaceOccupancyState.Empty;
    }

    private static bool HasSelfOrAncestor(string path, HashSet<string> recordPaths)
        => recordPaths.Contains(path) || GetStrictPrefixes(path).Any(recordPaths.Contains);

    private static IEnumerable<string> GetStrictPrefixes(string path)
    {
        for (var i = path.IndexOf('/', 1); i >= 0 && i < path.Length - 1; i = path.IndexOf('/', i + 1))
            yield return path[..(i + 1)];
    }

    private static string GetParentPath(string path)
    {
        var index = path.LastIndexOf('/', path.Length - 2);
        return index <= 0 ? string.Empty : path[..(index + 1)];
    }

    public static (DateTime From, DateTime To)? LeaseHoldRange(
        LeaseStatus status,
        DateTime start,
        DateTime end,
        DateTime? terminationDate)
        => status switch
        {
            LeaseStatus.Active or LeaseStatus.Draft or LeaseStatus.RevisionRequested or LeaseStatus.Ended
                => (start.Date, end.Date),
            LeaseStatus.Terminated => (start.Date, (terminationDate ?? end).Date),
            _ => null
        };

    public static IReadOnlyList<OccupancyRecord> GetBlockers(
        (int SpaceId, string Path) target,
        DateTime from,
        DateTime to,
        IEnumerable<OccupancyRecord> records,
        OccupancyExclusions exclusions)
    {
        var fromDay = from.Date;
        var toDay = to.Date;

        return records
            .Where(r => !IsExcluded(r, exclusions))
            .Where(r => r.From.Date <= toDay && fromDay <= r.To.Date)
            .Where(r => SpaceTreePolicy.IsAncestorOrSelf(target.Path, r.SpacePath)
                        || SpaceTreePolicy.IsAncestorOrSelf(r.SpacePath, target.Path))
            .ToList();
    }

    private static bool IsExcluded(OccupancyRecord record, OccupancyExclusions exclusions)
    {
        if (record.Kind == OccupancyKind.PreAllocation)
            return exclusions.PreAllocationIds?.Contains(record.Id) == true;

        if (exclusions.LeaseId == record.Id)
            return true;

        return exclusions.LeaseGroupId.HasValue && record.LeaseGroupId == exclusions.LeaseGroupId;
    }
}
