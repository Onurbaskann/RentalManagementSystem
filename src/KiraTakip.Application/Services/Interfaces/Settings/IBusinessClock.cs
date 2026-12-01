namespace KiraTakip.Services.Interfaces.Settings;

public interface IBusinessClock
{
    DateTime Now { get; }
    DateTime Today { get; }
    TimeZoneInfo TimeZone { get; }
    DateTime ToBusinessTime(DateTime utc);
}
