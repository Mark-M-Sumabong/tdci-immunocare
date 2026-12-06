using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// Shared Step 3 test data. "Now" is Friday 20 February 2026, 09:10 in Manila (01:10 UTC). The clinic opens Monday to
/// Friday 08:00–12:00 and 13:00–17:00 (a lunch break), Saturday 08:00–12:00, and is closed on Sundays and on
/// Wednesday 25 February; slots are 30 minutes for 2 people.
/// </summary>
internal static class ClinicScheduleTestData
{
    public const string Manila = "Asia/Manila";
    public const int ClinicId = 7;
    public const int Peme = 1;
    public const int Vaccination = 4;

    public static readonly DateTimeOffset Now = new(2026, 2, 20, 1, 10, 0, TimeSpan.Zero);
    public static readonly DateOnly Friday = new(2026, 2, 20);
    public static readonly DateOnly Saturday = new(2026, 2, 21);
    public static readonly DateOnly Sunday = new(2026, 2, 22);
    public static readonly DateOnly Monday = new(2026, 2, 23);
    public static readonly DateOnly Tuesday = new(2026, 2, 24);
    public static readonly DateOnly ClosureDay = new(2026, 2, 25);
    public static readonly ClinicScheduleSettings Settings = new();

    private static readonly OpeningInterval[] Weekday = [new(new(8, 0), new(12, 0)), new(new(13, 0), new(17, 0))];

    public static ClinicCalendarFacts Calendar(string timeZoneId = Manila, int capacity = 2) => new(
        timeZoneId,
        SlotLengthMinutes: 30,
        CapacityPerSlot: capacity,
        new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>>
        {
            [DayOfWeek.Monday] = Weekday,
            [DayOfWeek.Tuesday] = Weekday,
            [DayOfWeek.Wednesday] = Weekday,
            [DayOfWeek.Thursday] = Weekday,
            [DayOfWeek.Friday] = Weekday,
            [DayOfWeek.Saturday] = [new(new(8, 0), new(12, 0))],
        },
        new HashSet<DateOnly> { ClosureDay });

    public static ClinicFacts Clinic(
        int id = ClinicId,
        string name = "HealthFirst Medical Center",
        bool active = true,
        bool accredited = true,
        IReadOnlyCollection<int>? services = null,
        ClinicCalendarFacts? calendar = null) =>
        new(id, name, "Pasay City", active, accredited, services ?? [Peme, Vaccination], calendar ?? Calendar());

    /// <summary>A draft with Step 2 complete (PEME), a far target date, the PEME turnaround and no deployment.</summary>
    public static DraftScheduleFacts Draft(
        DateOnly? target = null,
        int? turnaround = 4,
        DateOnly? joining = null,
        IReadOnlyList<int>? services = null,
        bool serviceCoverageComplete = true) =>
        new(new ScheduleWarningFacts(target ?? new DateOnly(2026, 3, 31), turnaround, joining),
            services ?? [Peme],
            ["PEME"],
            serviceCoverageComplete);

    public static SlotBookings Bookings(params (DateOnly Date, TimeOnly Time, int Count)[] slots) =>
        new(slots.ToDictionary(s => (ClinicId, s.Date, s.Time), s => s.Count));

    public static LocalNow ManilaNow => LocalNow.In(Manila, Now);

    /// <summary>A clock stopped at <see cref="Now"/>.</summary>
    public sealed class FixedClock(DateTimeOffset? now = null) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now ?? Now;
    }
}
