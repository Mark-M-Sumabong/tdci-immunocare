using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;

namespace ImmunoCare.Application.Clinics;

/// <summary>The names of the fields a refused change of a clinic points at.</summary>
public static class ClinicFields
{
    public const string Version = "version";
    public const string IdempotencyKey = "idempotencyKey";
    public const string Name = "name";
    public const string City = "city";
    public const string Address = "address";
    public const string Phone = "phone";
    public const string Email = "email";
    public const string Title = "title";
    public const string Active = "active";
    public const string IsActive = "isActive";
    public const string Accreditations = "accreditations";
    public const string ServiceTypeIds = "serviceTypeIds";
    public const string TimeZoneId = "timeZoneId";
    public const string Hours = "hours";
    public const string SlotLengthMinutes = "slotLengthMinutes";
    public const string CapacityPerSlot = "capacityPerSlot";
    public const string From = "from";
    public const string To = "to";
    public const string Reference = "reference";
    public const string StartsOn = "startsOn";
    public const string EndsOn = "endsOn";
    public const string EndedOn = "endedOn";
    public const string Reason = "reason";
    public const string Notes = "notes";
    public const string ItemCode = "itemCode";
    public const string ItemName = "itemName";
    public const string Kind = "kind";
    public const string PackageId = "packageId";
    public const string InclusionIds = "inclusionIds";
    public const string Price = "price";
}

/// <summary>Weekly hours, slots and closures (docs/architecture/clinic-management.md, section 3.3).</summary>
public static class ClinicScheduleRules
{
    public const int MaxClosureDays = 60;
    public const int MaxClosureYearsAhead = 2;
    public const int MaxIntervalsPerDay = 4;

    public const string UnknownTimeZone = "Choose a time zone from the list.";
    public const string PastClosure = "Choose today or a later date.";
    public const string AlreadyClosed = "The clinic is closed then already.";
    public const string ClosureBackwards = "This can't be before the first day.";

    public static readonly string SlotLengthRange = $"Enter {Clinic.MinSlotLengthMinutes} to {Clinic.MaxSlotLengthMinutes} minutes.";
    public static readonly string CapacityRange = $"Enter {Clinic.MinCapacityPerSlot} to {Clinic.MaxCapacityPerSlot}.";
    public static readonly string ClosureTooLong = $"A closure can cover at most {MaxClosureDays} days.";
    public static readonly string ClosureTooFar = $"Choose a date within {MaxClosureYearsAhead} years.";

    public static string Overlapping(DayOfWeek day) => $"{day}: each period must open before it closes, and periods can't overlap.";

    public static string TooManyPeriods(DayOfWeek day) => $"{day}: enter at most {MaxIntervalsPerDay} periods.";

    public static string ShorterThanASlot(DayOfWeek day) => $"{day}: a period is shorter than one slot, so nobody could be booked in it.";

    /// <summary>Only names the server knows: every slot is worked out in this zone.</summary>
    public static void CheckTimeZone(string? timeZoneId, FieldErrors errors)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId) || timeZoneId.Length > Clinic.TimeZoneIdMaxLength
            || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone) || !zone.HasIanaId)
        {
            errors.Add(ClinicFields.TimeZoneId, UnknownTimeZone);
        }
    }

    /// <summary>No hours at all is allowed: such a clinic can't be booked, and says so (<c>no-hours</c>).</summary>
    public static void CheckSchedule(
        IReadOnlyDictionary<DayOfWeek, IReadOnlyList<OpeningInterval>> hours, int slotLengthMinutes, int capacityPerSlot, FieldErrors errors)
    {
        var slotIsValid = slotLengthMinutes is >= Clinic.MinSlotLengthMinutes and <= Clinic.MaxSlotLengthMinutes;
        if (!slotIsValid)
        {
            errors.Add(ClinicFields.SlotLengthMinutes, SlotLengthRange);
        }

        if (capacityPerSlot is < Clinic.MinCapacityPerSlot or > Clinic.MaxCapacityPerSlot)
        {
            errors.Add(ClinicFields.CapacityPerSlot, CapacityRange);
        }

        foreach (var (day, periods) in hours.OrderBy(h => h.Key))
        {
            if (periods.Count > MaxIntervalsPerDay)
            {
                errors.Add(ClinicFields.Hours, TooManyPeriods(day));
            }
            else if (!ClinicSlots.AreValid(periods))
            {
                errors.Add(ClinicFields.Hours, Overlapping(day));
            }
            else if (slotIsValid && periods.Any(p => p.ClosesAt - p.OpensAt < TimeSpan.FromMinutes(slotLengthMinutes)))
            {
                errors.Add(ClinicFields.Hours, ShorterThanASlot(day));
            }
        }
    }

    /// <param name="today">On the clinic's calendar.</param>
    public static void CheckClosure(DateOnly from, DateOnly to, DateOnly today, FieldErrors errors)
    {
        if (from < today)
        {
            errors.Add(ClinicFields.From, PastClosure);
        }

        if (to < from)
        {
            errors.Add(ClinicFields.To, ClosureBackwards);
        }
        else if (to.DayNumber - from.DayNumber >= MaxClosureDays)
        {
            errors.Add(ClinicFields.To, ClosureTooLong);
        }
        else if (to > today.AddYears(MaxClosureYearsAhead))
        {
            errors.Add(ClinicFields.To, ClosureTooFar);
        }
    }

    /// <summary>The days a closure adds; those already closed keep their own reason.</summary>
    public static IReadOnlyList<DateOnly> NewClosureDays(DateOnly from, DateOnly to, IReadOnlySet<DateOnly> closed) =>
        Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays).Where(day => !closed.Contains(day)).ToList();
}
