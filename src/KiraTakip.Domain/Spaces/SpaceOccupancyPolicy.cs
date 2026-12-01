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

public static class SpaceOccupancyPolicy
{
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
