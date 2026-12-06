namespace ImmunoCare.Domain.Clinics;

/// <summary>An opening interval of one day, in the clinic's local time; <see cref="OpensAt"/> is before <see cref="ClosesAt"/>.</summary>
public readonly record struct OpeningInterval(TimeOnly OpensAt, TimeOnly ClosesAt);

/// <summary>
/// How a clinic's day is cut into appointment slots (docs/architecture/medical-request-draft.md, section 12.3).
/// </summary>
public static class ClinicSlots
{
    /// <summary>
    /// The start times of a day's slots: from each interval's opening time, one every
    /// <paramref name="slotLengthMinutes"/>, as long as the slot ends by the closing time. In time order.
    /// </summary>
    /// <exception cref="ArgumentException">The intervals are invalid or overlap (see <see cref="AreValid"/>).</exception>
    public static IReadOnlyList<TimeOnly> StartTimes(IReadOnlyCollection<OpeningInterval> intervals, int slotLengthMinutes)
    {
        if (slotLengthMinutes is < Clinic.MinSlotLengthMinutes or > Clinic.MaxSlotLengthMinutes)
        {
            throw new ArgumentOutOfRangeException(nameof(slotLengthMinutes), slotLengthMinutes, "Unsupported slot length.");
        }

        if (!AreValid(intervals))
        {
            throw new ArgumentException("Opening intervals must each open before they close and must not overlap.", nameof(intervals));
        }

        var slot = TimeSpan.FromMinutes(slotLengthMinutes);
        var starts = new List<TimeOnly>();
        foreach (var interval in intervals.OrderBy(i => i.OpensAt))
        {
            // Minutes since midnight avoid TimeOnly wrapping past 24:00.
            var start = interval.OpensAt.ToTimeSpan();
            var close = interval.ClosesAt.ToTimeSpan();
            for (; start + slot <= close; start += slot)
            {
                starts.Add(TimeOnly.FromTimeSpan(start));
            }
        }

        return starts;
    }

    /// <summary>Each interval opens before it closes, and no two intervals of the day overlap (touching is fine).</summary>
    public static bool AreValid(IReadOnlyCollection<OpeningInterval> intervals)
    {
        if (intervals.Any(i => i.OpensAt >= i.ClosesAt))
        {
            return false;
        }

        var ordered = intervals.OrderBy(i => i.OpensAt).ToList();
        return ordered.Zip(ordered.Skip(1)).All(pair => pair.First.ClosesAt <= pair.Second.OpensAt);
    }
}
