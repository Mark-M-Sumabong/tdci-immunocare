namespace ImmunoCare.Application.Dashboard;

/// <summary>
/// "Today", day boundaries and clock times in a client's own time zone. The server's time zone
/// never matters: a Manila client's day starts at 00:00 Manila time even on a UTC server.
/// </summary>
public sealed class ClientCalendar(TimeZoneInfo zone, DateTimeOffset now)
{
    public TimeZoneInfo Zone { get; } = zone;

    /// <summary>The current instant (any offset); kept for "last N days" windows.</summary>
    public DateTimeOffset Now { get; } = now;

    /// <summary>The client's calendar date right now.</summary>
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, Zone).DateTime);

    /// <summary>The UTC instant when <paramref name="date"/> begins in the client's time zone.</summary>
    public DateTimeOffset StartOfDayUtc(DateOnly date)
    {
        var midnight = date.ToDateTime(TimeOnly.MinValue);
        // Where a daylight-saving jump skips midnight, the day starts at the first valid minute.
        while (Zone.IsInvalidTime(midnight))
        {
            midnight = midnight.AddMinutes(30);
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(midnight, Zone), TimeSpan.Zero);
    }

    /// <summary>The client's wall-clock time of <paramref name="instant"/>.</summary>
    public TimeOnly LocalTimeOf(DateTimeOffset instant) =>
        TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);
}
