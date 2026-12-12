namespace Ledger.Domain.Services;

/// <summary>
/// Asia/Dhaka helper. Dhaka is a fixed UTC+06:00 (no DST), so a constant offset is
/// used; this behaves identically on Linux and Windows regardless of server time zone.
/// </summary>
public static class DhakaTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(6);

    public static (DateTimeOffset StartUtc, DateTimeOffset EndExclusiveUtc) GetUtcDayRange(DateOnly dhakaDate)
    {
        var start = new DateTimeOffset(dhakaDate.ToDateTime(TimeOnly.MinValue), Offset);
        return (start.ToUniversalTime(), start.AddDays(1).ToUniversalTime());
    }

    public static DateTimeOffset ToDhaka(DateTimeOffset value) => value.ToOffset(Offset);

    public static DateOnly ToDhakaDate(DateTimeOffset value) =>
        DateOnly.FromDateTime(value.ToOffset(Offset).DateTime);

    /// <summary>ISO-8601 with explicit +06:00, e.g. 2026-12-12T00:00:00+06:00.</summary>
    public static string ToDhakaIsoString(DateTimeOffset value) =>
        value.ToOffset(Offset).ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);

    public static DateOnly Today(DateTimeOffset utcNow) => ToDhakaDate(utcNow);
}
