using KiraTakip.Models.Settings;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Settings;

namespace KiraTakip.Tests;

internal sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = utcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Set(DateTimeOffset utcNow) => _utcNow = utcNow;

    public void Advance(TimeSpan duration) => _utcNow = _utcNow.Add(duration);
}

internal static class TestBusinessClock
{
    public static IBusinessClock Create(
        TimeProvider? timeProvider = null,
        string? timeZoneId = null)
        => new BusinessClock(
            timeProvider ?? TimeProvider.System,
            new TestOperationalPolicyProvider(
                timeZoneId == null
                    ? null
                    : new OperationalPolicySettings { BusinessTimeZoneId = timeZoneId }));

    public static IBusinessClock At(DateTimeOffset utcNow, string? timeZoneId = null)
        => Create(new MutableTimeProvider(utcNow), timeZoneId);
}
