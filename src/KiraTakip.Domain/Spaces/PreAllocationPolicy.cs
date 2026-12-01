using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Spaces;

public enum PreAllocationViolation
{
    SpaceInactive = 1,
    NotRentable = 2,
    NotPreAllocatable = 3,
    SpaceShared = 4,
    HoldUntilNotInFuture = 5,
    StartAfterEnd = 6
}

public static class PreAllocationPolicy
{
    public static bool IsActive(PreAllocationStatus status, DateTime holdUntil, DateTime now)
        => status == PreAllocationStatus.Active && now < holdUntil;

    public static IReadOnlyList<PreAllocationViolation> GetCreateViolations(
        bool spaceIsActive,
        SpaceUsage usage,
        bool isPreAllocatable,
        bool isShared,
        DateTime now,
        DateTime holdUntil,
        DateTime start,
        DateTime end)
    {
        var violations = new List<PreAllocationViolation>();

        if (!spaceIsActive)
            violations.Add(PreAllocationViolation.SpaceInactive);

        if (usage != SpaceUsage.Rentable)
            violations.Add(PreAllocationViolation.NotRentable);

        if (!isPreAllocatable)
            violations.Add(PreAllocationViolation.NotPreAllocatable);

        if (isShared)
            violations.Add(PreAllocationViolation.SpaceShared);

        if (holdUntil <= now)
            violations.Add(PreAllocationViolation.HoldUntilNotInFuture);

        if (start > end)
            violations.Add(PreAllocationViolation.StartAfterEnd);

        return violations;
    }

    public static bool CanExtend(PreAllocationStatus status, DateTime holdUntil, DateTime newHoldUntil, DateTime now)
        => IsActive(status, holdUntil, now) && newHoldUntil > now;

    public static bool CanCancel(PreAllocationStatus status, DateTime holdUntil, DateTime now)
        => IsActive(status, holdUntil, now);

    public static (IReadOnlyList<int> ToConvert, IReadOnlyList<int> ToRemove) PlanOnDraft(
        IReadOnlyCollection<int> draftSpaceIds,
        DateTime draftStart,
        DateTime draftEnd,
        IEnumerable<(int Id, int SpaceId, DateTime StartDate, DateTime EndDate)> tenantActivePreAllocations)
    {
        var toConvert = new List<int>();
        var toRemove = new List<int>();
        var draftFrom = draftStart.Date;
        var draftTo = draftEnd.Date;

        foreach (var (id, spaceId, startDate, endDate) in tenantActivePreAllocations)
        {
            if (!draftSpaceIds.Contains(spaceId))
                toRemove.Add(id);
            else if (startDate.Date <= draftTo && draftFrom <= endDate.Date)
                toConvert.Add(id);
        }

        return (toConvert, toRemove);
    }
}
