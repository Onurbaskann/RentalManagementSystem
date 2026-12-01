namespace KiraTakip.Models.Settings;

public static class BusinessTimeZone
{
    public const string DefaultIanaId = "Europe/Istanbul";
    public const string DefaultWindowsId = "Turkey Standard Time";

    public static TimeZoneInfo Resolve(string? timeZoneId)
        => (string.IsNullOrWhiteSpace(timeZoneId) ? null : TryResolve(timeZoneId))
            ?? TryFind(DefaultIanaId)
            ?? TimeZoneInfo.FindSystemTimeZoneById(DefaultWindowsId);

    public static TimeZoneInfo? TryResolve(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
            return null;

        var id = timeZoneId.Trim();
        return TryFind(id) ?? TryFind(Convert(id));
    }

    private static string? Convert(string id)
    {
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windowsId))
            return windowsId;

        return TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var ianaId) ? ianaId : null;
    }

    private static TimeZoneInfo? TryFind(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return null;

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }
}
