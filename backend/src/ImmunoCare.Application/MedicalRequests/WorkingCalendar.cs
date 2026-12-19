namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// A client's working days (medical-request-detail.md, decision 2): Monday to Friday, except the client's holidays,
/// on the client's clock. Pure: no database and no clock of its own.
/// </summary>
public sealed class WorkingCalendar
{
    private readonly HashSet<DateOnly> _holidays;

    public WorkingCalendar(TimeZoneInfo zone, IEnumerable<DateOnly> holidays)
    {
        Zone = zone;
        _holidays = [.. holidays];
    }

    public TimeZoneInfo Zone { get; }

    public bool IsWorkingDay(DateOnly date) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !_holidays.Contains(date);

    /// <summary>The date <paramref name="workingDays"/> working days after <paramref name="date"/>; the date itself never counts.</summary>
    public DateOnly AddWorkingDays(DateOnly date, int workingDays)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(workingDays);
        var day = date;
        for (var added = 0; added < workingDays;)
        {
            day = day.AddDays(1);
            if (IsWorkingDay(day))
            {
                added++;
            }
        }

        return day;
    }

    /// <summary>How many working days fall after <paramref name="from"/> up to and including <paramref name="to"/>; 0 when <paramref name="to"/> isn't later.</summary>
    public int WorkingDaysBetween(DateOnly from, DateOnly to)
    {
        var count = 0;
        for (var day = from.AddDays(1); day <= to; day = day.AddDays(1))
        {
            if (IsWorkingDay(day))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>The client's calendar date at <paramref name="instant"/>.</summary>
    public DateOnly DateOf(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);

    /// <summary>The instant <paramref name="date"/> begins on the client's clock.</summary>
    public DateTimeOffset StartOf(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local));
    }

    /// <summary>
    /// The working time between two instants, in days: each working day counts as one whole day (24 hours on the
    /// client's clock), other days count nothing. 0 when <paramref name="to"/> isn't later.
    /// </summary>
    public decimal WorkingTimeInDays(DateTimeOffset from, DateTimeOffset to)
    {
        if (to <= from)
        {
            return 0m;
        }

        var total = 0m;
        for (var day = DateOf(from); day <= DateOf(to); day = day.AddDays(1))
        {
            if (!IsWorkingDay(day))
            {
                continue;
            }

            var dayStart = StartOf(day);
            var dayEnd = StartOf(day.AddDays(1));
            var start = from > dayStart ? from : dayStart;
            var end = to < dayEnd ? to : dayEnd;
            if (end > start)
            {
                total += (decimal)((end - start).Ticks) / (dayEnd - dayStart).Ticks;
            }
        }

        return total;
    }

    /// <summary>
    /// The instant <paramref name="workingDays"/> of working time after <paramref name="from"/>, counted as
    /// <see cref="WorkingTimeInDays"/> does: the inverse of it. Time on other days is skipped. Returns
    /// <paramref name="from"/> for 0 or less.
    /// </summary>
    public DateTimeOffset AddWorkingTime(DateTimeOffset from, decimal workingDays)
    {
        var left = workingDays;
        var cursor = from;
        while (left > 0m)
        {
            var day = DateOf(cursor);
            var dayStart = StartOf(day);
            var dayEnd = StartOf(day.AddDays(1));
            if (IsWorkingDay(day))
            {
                var length = (dayEnd - dayStart).Ticks;
                var available = (decimal)(dayEnd - cursor).Ticks / length;
                if (left <= available)
                {
                    return cursor.AddTicks((long)Math.Round(left * length, MidpointRounding.AwayFromZero));
                }

                left -= available;
            }

            cursor = dayEnd;
        }

        return cursor;
    }
}
