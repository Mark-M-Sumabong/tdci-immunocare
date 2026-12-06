namespace ImmunoCare.Application.MedicalRequests;

/// <summary>One line of the AI Assist – Schedule Optimization checklist.</summary>
/// <param name="Code"><c>shortest-wait</c>, <c>accredited-for-services</c> or <c>within-target</c>.</param>
public sealed record ScheduleCheck(string Code, bool Ok, string Text);

/// <summary>A better slot to offer with "Apply suggestion".</summary>
/// <param name="StartTime"><c>HH:mm</c> on the clinic's clock.</param>
public sealed record ScheduleSuggestion(ClinicReference Clinic, DateOnly Date, string StartTime, string Explanation);

/// <summary>
/// GET .../recommendations/schedule?draftId= (section 12.9). <see cref="Suggestion"/> is null when the schedule is
/// optimal or nothing qualifies. The completion-rate line is left out: there is no data (TODO(clinic-metrics)).
/// </summary>
public sealed record ScheduleRecommendation(bool Optimal, IReadOnlyList<ScheduleCheck> Checks, ScheduleSuggestion? Suggestion)
{
    public static readonly ScheduleRecommendation Empty = new(false, [], null);
}

/// <summary>The schedule recommendation for one of the caller's drafts. Implemented by <see cref="ScheduleRecommendationService"/>.</summary>
public interface IScheduleRecommendations
{
    /// <summary>Null when the draft doesn't exist in the client or is another user's (404).</summary>
    Task<ScheduleRecommendation?> GetAsync(int draftId, CancellationToken cancellationToken);
}

/// <summary>
/// TODO(recommendations): fixed rules until real schedule optimisation exists (waiting times, completion rates,
/// travel). The suggestion is the earliest available slot, within <see cref="HorizonDays"/> days, at an offered
/// clinic with every selected service, that raises no warning; ties go to the clinic's name.
/// </summary>
public static class ScheduleRecommendationRules
{
    public const int HorizonDays = 60;
    public const string ShortestWait = "shortest-wait";
    public const string AccreditedForServices = "accredited-for-services";
    public const string WithinTarget = "within-target";
    public const string SuggestionExplanation = "Earliest available slot at an accredited clinic for the selected services.";

    /// <summary>The recommendation for a draft's saved schedule, given the offered clinics and their bookings.</summary>
    /// <param name="offered">Offered clinics with every selected service (<see cref="IClinicScheduleStore.ListOfferedClinicsAsync"/>).</param>
    /// <param name="bookings">Their bookings over the horizon, not counting the draft.</param>
    public static ScheduleRecommendation For(
        StoredClinicSchedule stored,
        IReadOnlyList<ClinicFacts> offered,
        SlotBookings bookings,
        DateTimeOffset now,
        ClinicScheduleSettings settings)
    {
        if (!stored.Draft.ServiceCoverageComplete)
        {
            return ScheduleRecommendation.Empty;
        }

        var warningFacts = stored.Draft.WarningFacts;
        DateOnly? earliestAvailable = null;
        (ClinicFacts Clinic, DateOnly Date, TimeOnly Time)? best = null;
        foreach (var clinic in offered.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            var (firstAvailable, firstWithoutWarnings) = Scan(clinic, bookings, now, warningFacts, settings);
            if (firstAvailable is { } available && (earliestAvailable is null || available < earliestAvailable))
            {
                earliestAvailable = available;
            }

            if (firstWithoutWarnings is { } slot
                && (best is null || (slot.Date, slot.Time).CompareTo((best.Value.Date, best.Value.Time)) < 0))
            {
                best = (clinic, slot.Date, slot.Time);
            }
        }

        var checks = new List<ScheduleCheck>();
        if (stored.Clinic is { } chosen && stored.AppointmentDate is { } date && stored.AppointmentStartTime is not null)
        {
            var services = string.Join(", ", stored.Draft.SelectedServiceNames);
            checks.Add(new ScheduleCheck(ShortestWait, earliestAvailable is null || date <= earliestAvailable, "Shortest waiting time"));
            checks.Add(new ScheduleCheck(AccreditedForServices, offered.Any(c => c.Id == chosen.Id), $"Accredited for {services}"));
            checks.Add(new ScheduleCheck(
                WithinTarget,
                ScheduleWarnings.For(date, warningFacts, settings.MinDaysBeforeJoining).Count == 0,
                $"Within target completion date ({ClinicScheduleFormats.FormatMessageDate(warningFacts.TargetCompletionDate)})"));
        }

        var optimal = checks.Count > 0 && checks.All(c => c.Ok);
        var isCurrent = best is { } b
            && b.Clinic.Id == stored.Clinic?.Id && b.Date == stored.AppointmentDate && b.Time == stored.AppointmentStartTime;
        var suggestion = optimal || best is null || isCurrent
            ? null
            : new ScheduleSuggestion(best.Value.Clinic.Reference, best.Value.Date, ClinicScheduleFormats.FormatTime(best.Value.Time), SuggestionExplanation);

        return new ScheduleRecommendation(optimal, checks, suggestion);
    }

    /// <summary>The clinic's first available date, and its first available slot without warnings, within the horizon.</summary>
    private static (DateOnly? FirstAvailable, (DateOnly Date, TimeOnly Time)? FirstWithoutWarnings) Scan(
        ClinicFacts clinic, SlotBookings bookings, DateTimeOffset now, ScheduleWarningFacts warningFacts, ClinicScheduleSettings settings)
    {
        var clinicNow = LocalNow.In(clinic.Calendar.TimeZoneId, now);
        DateOnly? firstAvailable = null;
        for (var date = clinicNow.Today; date <= clinicNow.Today.AddDays(HorizonDays); date = date.AddDays(1))
        {
            if (date > warningFacts.JoiningDate)
            {
                break;
            }

            var free = ClinicAvailabilityCalculator.Slots(clinic.Id, clinic.Calendar, date, bookings, clinicNow)
                .FirstOrDefault(s => s.Status == SlotStatus.Available);
            if (free is null)
            {
                continue;
            }

            firstAvailable ??= date;
            if (ScheduleWarnings.For(date, warningFacts, settings.MinDaysBeforeJoining).Count == 0)
            {
                return (firstAvailable, (date, free.StartTime));
            }
        }

        return (firstAvailable, null);
    }
}

/// <summary>Loads what <see cref="ScheduleRecommendationRules"/> needs and applies them.</summary>
public sealed class ScheduleRecommendationService(IClinicScheduleStore store, TimeProvider clock, ClinicScheduleSettings settings)
    : IScheduleRecommendations
{
    public async Task<ScheduleRecommendation?> GetAsync(int draftId, CancellationToken cancellationToken)
    {
        var stored = await store.GetStoredAsync(draftId, cancellationToken);
        if (stored is null)
        {
            return null;
        }

        if (!stored.Draft.ServiceCoverageComplete)
        {
            return ScheduleRecommendation.Empty;
        }

        var now = clock.GetUtcNow();
        var offered = await store.ListOfferedClinicsAsync(stored.Draft.SelectedServiceTypeIds, cancellationToken);
        if (offered.Count == 0)
        {
            return ScheduleRecommendationRules.For(stored, offered, SlotBookings.None, now, settings);
        }

        // Clinic calendars may differ by a day at most; a day either side covers every clinic's horizon.
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var bookings = await store.CountBookingsAsync(
            offered.Select(c => c.Id).ToList(), today.AddDays(-1), today.AddDays(ScheduleRecommendationRules.HorizonDays + 1), draftId, cancellationToken);
        return ScheduleRecommendationRules.For(stored, offered, bookings, now, settings);
    }
}
