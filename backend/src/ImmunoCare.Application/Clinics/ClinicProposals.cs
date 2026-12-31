using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;

namespace ImmunoCare.Application.Clinics;

/// <summary>
/// A clinic as it would be after a change. Looking at a change and saving it both use this, so they count the same
/// appointments (docs/architecture/clinic-management.md, section 3.3).
/// </summary>
public static class ClinicProposals
{
    public const string EnterHours = "Send the hours, or an empty list for a clinic without any.";
    public const string WrongPeriod = "Enter a day of the week with an opening and a closing time as HH:MM.";
    public const string ChooseServices = "Send the services, or an empty list for a clinic without any.";
    public const string UnknownService = "Choose services from the list.";
    public const string ChooseDay = "Choose the day.";

    private static readonly Dictionary<string, DayOfWeek> Days =
        Enum.GetValues<DayOfWeek>().ToDictionary(d => d.ToString(), StringComparer.OrdinalIgnoreCase);

    /// <summary>With the errors when something is wrong; the facts are then incomplete.</summary>
    public static ClinicFacts WithSchedule(ClinicFacts clinic, IReadOnlyList<ClinicPeriodInput>? hours, int? slotLengthMinutes, int? capacityPerSlot, FieldErrors errors)
    {
        var week = new Dictionary<DayOfWeek, List<OpeningInterval>>();
        if (hours is null)
        {
            errors.Add(ClinicFields.Hours, EnterHours);
        }

        foreach (var period in hours ?? [])
        {
            if (period?.Day is { } name && Days.TryGetValue(name.Trim(), out var day)
                && ClinicScheduleFormats.ParseTime(period.OpensAt) is { } opens && ClinicScheduleFormats.ParseTime(period.ClosesAt) is { } closes)
            {
                (week.TryGetValue(day, out var periods) ? periods : week[day] = []).Add(new OpeningInterval(opens, closes));
            }
            else if (!errors.Has(ClinicFields.Hours))
            {
                errors.Add(ClinicFields.Hours, WrongPeriod);
            }
        }

        var calendar = clinic.Calendar with
        {
            SlotLengthMinutes = slotLengthMinutes ?? 0,
            CapacityPerSlot = capacityPerSlot ?? 0,
            Hours = week.ToDictionary(d => d.Key, d => (IReadOnlyList<OpeningInterval>)[.. d.Value.OrderBy(p => p.OpensAt)]),
        };
        ClinicScheduleRules.CheckSchedule(calendar.Hours, calendar.SlotLengthMinutes, calendar.CapacityPerSlot, errors);
        return clinic with { Calendar = calendar };
    }

    /// <param name="offerable">The services that can be added. One the clinic offers already may stay.</param>
    public static ClinicFacts WithServices(ClinicFacts clinic, IReadOnlyList<int>? serviceTypeIds, IReadOnlySet<int> offerable, FieldErrors errors)
    {
        if (serviceTypeIds is null)
        {
            errors.Add(ClinicFields.ServiceTypeIds, ChooseServices);
        }
        else if (serviceTypeIds.Any(id => !offerable.Contains(id) && !clinic.ServiceTypeIds.Contains(id)))
        {
            errors.Add(ClinicFields.ServiceTypeIds, UnknownService);
        }

        return clinic with { ServiceTypeIds = serviceTypeIds?.ToHashSet() ?? [] };
    }

    /// <param name="today">On the clinic's calendar.</param>
    /// <returns>The clinic with the days closed, and which of them weren't yet.</returns>
    public static (ClinicFacts Clinic, IReadOnlyList<DateOnly> Added) WithClosure(ClinicFacts clinic, DateOnly? from, DateOnly? to, DateOnly today, FieldErrors errors)
    {
        if (from is not { } first)
        {
            errors.Add(ClinicFields.From, ChooseDay);
            return (clinic, []);
        }

        var last = to ?? first;
        ClinicScheduleRules.CheckClosure(first, last, today, errors);
        if (!errors.IsEmpty)
        {
            return (clinic, []);
        }

        var added = ClinicScheduleRules.NewClosureDays(first, last, clinic.Calendar.Closures);
        if (added.Count == 0)
        {
            errors.Add(ClinicFields.From, ClinicScheduleRules.AlreadyClosed);
        }

        return (clinic with { Calendar = clinic.Calendar with { Closures = clinic.Calendar.Closures.Concat(added).ToHashSet() } }, added);
    }
}
