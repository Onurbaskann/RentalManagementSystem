using KiraTakip.Models.Settings;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Settings;

namespace KiraTakip.Tests;

public class BusinessClockTests
{
    private static readonly DateTimeOffset UtcNow = new(2026, 8, 13, 7, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(2026, 1, 15, 10, 30, 13, 30)]
    [InlineData(2026, 8, 13, 7, 0, 10, 0)]
    public void ToBusinessTime_ShouldConvertUtcToIstanbulWithFixedPlusThreeOffset(
        int year, int month, int day, int hour, int minute, int expectedHour, int expectedMinute)
    {
        var clock = TestBusinessClock.At(UtcNow);
        var utc = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Utc);

        var result = clock.ToBusinessTime(utc);

        Assert.Equal(new DateTime(year, month, day, expectedHour, expectedMinute, 0), result);
        Assert.Equal(DateTimeKind.Unspecified, result.Kind);
    }

    [Fact]
    public void ToBusinessTime_ShouldTreatUnspecifiedValueAsUtc()
    {
        var clock = TestBusinessClock.At(UtcNow);

        var result = clock.ToBusinessTime(new DateTime(2026, 1, 15, 10, 30, 0, DateTimeKind.Unspecified));

        Assert.Equal(new DateTime(2026, 1, 15, 13, 30, 0), result);
    }

    [Fact]
    public void NowAndToday_ShouldFollowManualTime()
    {
        var provider = new MutableTimeProvider(new DateTimeOffset(2026, 8, 13, 20, 30, 0, TimeSpan.Zero));
        var clock = TestBusinessClock.Create(provider);

        Assert.Equal(new DateTime(2026, 8, 13, 23, 30, 0), clock.Now);
        Assert.Equal(new DateTime(2026, 8, 13), clock.Today);

        provider.Advance(TimeSpan.FromHours(1));

        Assert.Equal(new DateTime(2026, 8, 14, 0, 30, 0), clock.Now);
        Assert.Equal(new DateTime(2026, 8, 14), clock.Today);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Not/A_Zone")]
    public void TimeZone_ShouldFallBackToDefaultWhenSettingMissingEmptyOrInvalid(string? timeZoneId)
    {
        var clock = TestBusinessClock.At(UtcNow, timeZoneId);

        Assert.Equal(new DateTime(2026, 8, 13, 10, 0, 0), clock.Now);
    }

    [Theory]
    [InlineData(BusinessTimeZone.DefaultIanaId)]
    [InlineData(BusinessTimeZone.DefaultWindowsId)]
    public void TimeZone_ShouldAcceptIanaAndWindowsIds(string timeZoneId)
    {
        var clock = TestBusinessClock.At(UtcNow, timeZoneId);

        Assert.Equal(new DateTime(2026, 8, 13, 10, 0, 0), clock.Now);
    }

    [Fact]
    public void Now_ShouldUseDefaultZoneUntilSettingsLoadThenConfiguredZone()
    {
        var provider = new LoadablePolicyProvider();
        var clock = new BusinessClock(new MutableTimeProvider(UtcNow), provider);

        Assert.Equal(new DateTime(2026, 8, 13, 10, 0, 0), clock.Now);

        provider.Load(new OperationalPolicySettings { BusinessTimeZoneId = "UTC" });

        Assert.Equal(new DateTime(2026, 8, 13, 7, 0, 0), clock.Now);
    }

    [Fact]
    public void TimeZone_ShouldUseConfiguredZone()
    {
        var clock = TestBusinessClock.At(UtcNow, "UTC");

        Assert.Equal(new DateTime(2026, 8, 13, 7, 0, 0), clock.Now);
    }

    [Fact]
    public void Definitions_ShouldDefaultBusinessTimeZoneWhenKeyIsMissingOrBlank()
    {
        var missing = SystemSettingDefinitions.CreateOperationalPolicy(OperationalValues(null));
        var blank = SystemSettingDefinitions.CreateOperationalPolicy(OperationalValues("  "));
        var configured = SystemSettingDefinitions.CreateOperationalPolicy(OperationalValues(" UTC "));

        Assert.Equal(BusinessTimeZone.DefaultIanaId, missing.BusinessTimeZoneId);
        Assert.Equal(BusinessTimeZone.DefaultIanaId, blank.BusinessTimeZoneId);
        Assert.Equal("UTC", configured.BusinessTimeZoneId);
    }

    private sealed class LoadablePolicyProvider : IOperationalPolicyProvider
    {
        private OperationalPolicySettings? _current;

        public OperationalPolicySettings Current
            => _current ?? throw new InvalidOperationException("Operasyonel sistem ayarları henüz yüklenmedi.");

        public void Load(OperationalPolicySettings settings) => _current = settings;

        public bool TryGetCurrent(out OperationalPolicySettings settings)
        {
            settings = _current!;
            return _current != null;
        }

        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static Dictionary<string, string> OperationalValues(string? timeZoneId)
    {
        var values = SystemSettingDefinitions.All
            .Where(definition => definition.Key != SystemSettingDefinitions.General.BusinessTimeZoneId)
            .ToDictionary(
                definition => definition.Key,
                definition => definition.DefaultValue,
                StringComparer.OrdinalIgnoreCase);
        if (timeZoneId != null)
            values[SystemSettingDefinitions.General.BusinessTimeZoneId] = timeZoneId;
        return values;
    }
}
