using KiraTakip.Models.Settings;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Settings;

public sealed class BusinessClock(
    TimeProvider timeProvider,
    IOperationalPolicyProvider policyProvider) : IBusinessClock
{
    private readonly object _gate = new();
    private (string? Id, TimeZoneInfo Zone)? _cached;

    public TimeZoneInfo TimeZone
    {
        get
        {
            if (!policyProvider.TryGetCurrent(out var policy))
                return BusinessTimeZone.Resolve(null);

            var id = policy.BusinessTimeZoneId;
            lock (_gate)
            {
                if (_cached is { } cached && cached.Id == id)
                    return cached.Zone;

                var zone = BusinessTimeZone.Resolve(id);
                _cached = (id, zone);
                return zone;
            }
        }
    }

    public DateTime Now => ConvertUtc(timeProvider.GetUtcNow().UtcDateTime);

    public DateTime Today => Now.Date;

    public DateTime ToBusinessTime(DateTime utc)
        => ConvertUtc(utc.Kind == DateTimeKind.Utc ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    private DateTime ConvertUtc(DateTime utc)
        => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZone), DateTimeKind.Unspecified);
}
