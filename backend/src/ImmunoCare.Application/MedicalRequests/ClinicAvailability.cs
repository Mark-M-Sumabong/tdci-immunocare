using ImmunoCare.Domain.Clinics;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>A clinic's calendar: what decides its slots (section 12.3).</summary>
/// <param name="TimeZoneId">IANA zone of the clinic's clock.</param>
/// <param name="Hours">Opening intervals per weekday; a weekday that is missing is closed.</param>
/// <param name="Closures">Days the clinic is closed regardless of its hours.</param>
public sealed record ClinicCalendarFacts(
    string TimeZoneId,
    int SlotLengthMinutes,
    int CapacityPerSlot,
    IReadOnlyDictionary<DayOfWeek, IReadOnlyList<OpeningInterval>> Hours,
    IReadOnlySet<DateOnly> Closures)
{
    /// <summary>The start times of the day's slots; empty when the clinic is closed that day.</summary>
    public IReadOnlyList<TimeOnly> SlotsOn(DateOnly date) =>
        Closures.Contains(date) || !Hours.TryGetValue(date.DayOfWeek, out var intervals) || intervals.Count == 0
            ? []
            : ClinicSlots.StartTimes(intervals, SlotLengthMinutes);
}

/// <summary>A clinic as Step 3's rules need it, within the current client.</summary>
/// <param name="ServiceTypeIds">The service types the clinic offers.</param>
public sealed record ClinicFacts(
    int Id,
    string Name,
    string City,
    bool IsActive,
    bool IsAccredited,
    IReadOnlyCollection<int> ServiceTypeIds,
    ClinicCalendarFacts Calendar)
{
    /// <summary>Active and accredited: the only clinics Step 3 offers.</summary>
    public bool IsOffered => IsActive && IsAccredited;

    public ClinicReference Reference => new(Id, Name, City);
}

/// <summary>A clinic reference with what the screen shows of it.</summary>
public sealed record ClinicReference(int Id, string Name, string City);

/// <summary>
/// Bookings per slot: the requests past Draft at a clinic, date and start time (section 12.3). Drafts never count.
/// </summary>
public sealed class SlotBookings(IReadOnlyDictionary<(int ClinicId, DateOnly Date, TimeOnly StartTime), int> counts)
{
    public static readonly SlotBookings None = new(new Dictionary<(int, DateOnly, TimeOnly), int>());

    public int Count(int clinicId, DateOnly date, TimeOnly startTime) => counts.GetValueOrDefault((clinicId, date, startTime));
}

/// <summary>"Now" on a clinic's clock.</summary>
public readonly record struct LocalNow(DateOnly Today, TimeOnly Time)
{
    /// <summary>The wall-clock date and time of <paramref name="instant"/> in the IANA zone <paramref name="timeZoneId"/>.</summary>
    public static LocalNow In(string timeZoneId, DateTimeOffset instant)
    {
        var local = TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime;
        return new LocalNow(DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local));
    }
}

public enum SlotStatus
{
    Available,

    /// <summary>As many bookings as the slot's capacity.</summary>
    Full,

    /// <summary>Today, and the start time has passed (on the clinic's clock).</summary>
    Past,
}

public enum DayStatus
{
    Available,

    /// <summary>Every slot is full or past.</summary>
    Full,

    /// <summary>No opening hours that weekday, or a closure.</summary>
    Closed,

    /// <summary>Before today on the clinic's calendar.</summary>
    Past,

    /// <summary>After the deployment's joining date.</summary>
    Unavailable,
}

public sealed record SlotAvailability(TimeOnly StartTime, SlotStatus Status);

public sealed record DayAvailability(DateOnly Date, DayStatus Status);

/// <summary>Works out slot and day availability from a clinic's calendar and its bookings (section 12.3).</summary>
public static class ClinicAvailabilityCalculator
{
    /// <summary>The day's slots with their status; empty when the clinic is closed.</summary>
    public static IReadOnlyList<SlotAvailability> Slots(
        int clinicId, ClinicCalendarFacts calendar, DateOnly date, SlotBookings bookings, LocalNow now) =>
        calendar.SlotsOn(date)
            .Select(start => new SlotAvailability(start, StatusOf(clinicId, calendar, date, start, bookings, now)))
            .ToList();

    /// <summary>
    /// The status of every day of the month that starts on <paramref name="firstOfMonth"/>. A day is judged in this
    /// order: past, closed, after the joining date, full, available.
    /// </summary>
    public static IReadOnlyList<DayAvailability> Month(
        int clinicId, ClinicCalendarFacts calendar, DateOnly firstOfMonth, SlotBookings bookings, LocalNow now, DateOnly? joiningDate)
    {
        var days = new List<DayAvailability>();
        for (var date = firstOfMonth; date.Month == firstOfMonth.Month; date = date.AddDays(1))
        {
            days.Add(new DayAvailability(date, StatusOf(clinicId, calendar, date, bookings, now, joiningDate)));
        }

        return days;
    }

    public static DayStatus StatusOf(
        int clinicId, ClinicCalendarFacts calendar, DateOnly date, SlotBookings bookings, LocalNow now, DateOnly? joiningDate)
    {
        if (date < now.Today)
        {
            return DayStatus.Past;
        }

        var slots = calendar.SlotsOn(date);
        if (slots.Count == 0)
        {
            return DayStatus.Closed;
        }

        if (date > joiningDate)
        {
            return DayStatus.Unavailable;
        }

        return slots.Any(start => StatusOf(clinicId, calendar, date, start, bookings, now) == SlotStatus.Available)
            ? DayStatus.Available
            : DayStatus.Full;
    }

    /// <summary>The status of one slot, which must be one of the day's slots.</summary>
    public static SlotStatus StatusOf(
        int clinicId, ClinicCalendarFacts calendar, DateOnly date, TimeOnly startTime, SlotBookings bookings, LocalNow now)
    {
        if (date < now.Today || (date == now.Today && startTime <= now.Time))
        {
            return SlotStatus.Past;
        }

        return bookings.Count(clinicId, date, startTime) >= calendar.CapacityPerSlot ? SlotStatus.Full : SlotStatus.Available;
    }

    /// <summary>The API's name for a slot status: <c>available</c>, <c>full</c> or <c>past</c>.</summary>
    public static string Name(SlotStatus status) => status.ToString().ToLowerInvariant();

    /// <summary>The API's name for a day status: <c>available</c>, <c>full</c>, <c>closed</c>, <c>past</c> or <c>unavailable</c>.</summary>
    public static string Name(DayStatus status) => status.ToString().ToLowerInvariant();
}
