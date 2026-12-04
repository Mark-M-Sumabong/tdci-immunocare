using ImmunoCare.Application.Dashboard;

namespace ImmunoCare.UnitTests.Dashboard;

/// <summary>"Today" follows the client's time zone, never the server's.</summary>
public sealed class ClientCalendarTests
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    [Fact]
    public void Today_UsesClientZone_NotUtc()
    {
        // 23:30 UTC on Dec 3 is already 07:30 on Dec 4 in Manila (UTC+8).
        var calendar = new ClientCalendar(Manila, new DateTimeOffset(2026, 12, 3, 23, 30, 0, TimeSpan.Zero));

        Assert.Equal(new DateOnly(2026, 12, 4), calendar.Today);
    }

    [Fact]
    public void StartOfDayUtc_IsLocalMidnight()
    {
        var calendar = new ClientCalendar(Manila, DateTimeOffset.UtcNow);

        Assert.Equal(
            new DateTimeOffset(2026, 12, 3, 16, 0, 0, TimeSpan.Zero),
            calendar.StartOfDayUtc(new DateOnly(2026, 12, 4)));
    }

    [Fact]
    public void LocalTimeOf_ShowsClientWallClock()
    {
        var calendar = new ClientCalendar(Manila, DateTimeOffset.UtcNow);

        // An 08:00 Manila appointment is stored as 00:00 UTC.
        Assert.Equal(new TimeOnly(8, 0), calendar.LocalTimeOf(new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void StartOfDayUtc_WhenDaylightSavingSkipsMidnight_UsesFirstValidMinute()
    {
        // Santiago (Chile) moves its clocks from 00:00 to 01:00 on the first Sunday of September.
        var santiago = TimeZoneInfo.FindSystemTimeZoneById("America/Santiago");
        var calendar = new ClientCalendar(santiago, DateTimeOffset.UtcNow);

        var start = calendar.StartOfDayUtc(new DateOnly(2026, 9, 6));

        Assert.Equal(new TimeOnly(1, 0), calendar.LocalTimeOf(start));
    }
}
