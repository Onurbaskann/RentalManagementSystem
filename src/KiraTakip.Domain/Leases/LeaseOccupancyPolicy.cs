using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Leases;

public static class LeaseOccupancyPolicy
{
    public static OccupancyStatus DetermineStatus(
        bool hasActiveLease,
        int remainingDays,
        int expiringSoonThresholdDays)
    {
        if (!hasActiveLease) return OccupancyStatus.Vacant;

        return remainingDays <= expiringSoonThresholdDays
            ? OccupancyStatus.ExpiringSoon
            : OccupancyStatus.Leased;
    }

    public static bool IsExpiringSoon(
        LeaseStatus status,
        DateTime start,
        DateTime end,
        DateTime? terminationDate,
        DateTime today,
        int thresholdDays)
    {
        if (status is not (LeaseStatus.Active or LeaseStatus.Terminated)) return false;
        if (SpaceOccupancyPolicy.LeaseHoldRange(status, start, end, terminationDate) is not { } hold) return false;
        if (today.Date < hold.From || today.Date > hold.To) return false;

        var remaining = (hold.To - today.Date).Days;
        return DetermineStatus(true, remaining, thresholdDays) == OccupancyStatus.ExpiringSoon;
    }
}
