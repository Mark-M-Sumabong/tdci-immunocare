namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// Step 3's part of GET .../drafts/{id} (section 12.9). The clinic's name shows even for a clinic deactivated since.
/// </summary>
/// <param name="AppointmentStartTime"><c>HH:mm</c> on the clinic's clock.</param>
/// <param name="ScheduleWarnings">The saved schedule's warnings, worked out now.</param>
/// <param name="ClinicScheduleComplete">Step 3 passes the advance rules except slot capacity, which Next checks live.</param>
public sealed record ClinicScheduleView(
    ClinicReference? Clinic,
    DateOnly? AppointmentDate,
    string? AppointmentStartTime,
    string? AppointmentTimeZoneId,
    bool ScheduleWarningsAcknowledged,
    IReadOnlyList<ScheduleWarning> ScheduleWarnings,
    bool ClinicScheduleComplete)
{
    public static readonly ClinicScheduleView Empty = new(null, null, null, null, false, [], false);
}

/// <summary>A draft's saved Step 3 values with what is needed to judge them.</summary>
/// <param name="Clinic">The saved clinic's facts; null when none is saved.</param>
public sealed record StoredClinicSchedule(
    ClinicFacts? Clinic,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime,
    string? AppointmentTimeZoneId,
    bool ScheduleWarningsAcknowledged,
    DraftScheduleFacts Draft);

/// <summary>The answer to a Step 3 save: the usual result plus the schedule's warnings (also on success).</summary>
public sealed record ClinicScheduleSaveResult(DraftSaveResult Result, IReadOnlyList<ScheduleWarning> Warnings);

/// <summary>The 200 answer of PUT .../drafts/{id}/clinic-schedule: the saved draft and its schedule's warnings.</summary>
public sealed record ClinicScheduleSaved(
    int Id,
    string RequestNumber,
    [property: System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<Domain.Medical.MedicalRequestStage>))]
    Domain.Medical.MedicalRequestStage Status,
    uint Version,
    IReadOnlyList<ScheduleWarning> Warnings)
{
    public static ClinicScheduleSaved Of(DraftSaved saved, IReadOnlyList<ScheduleWarning> warnings) =>
        new(saved.Id, saved.RequestNumber, saved.Status, saved.Version, warnings);
}

/// <summary>
/// Saves and reads Step 3 of a draft (PUT .../drafts/{id}/clinic-schedule; permission medical-requests.create).
/// Implemented by <see cref="ClinicScheduleDraftService"/>; the data access is behind <see cref="IClinicScheduleStore"/>.
/// </summary>
public interface IClinicScheduleDrafts
{
    /// <summary>Replaces Step 3's values, checked in the input's mode. <see cref="ClinicScheduleInput.Version"/> is required.</summary>
    Task<ClinicScheduleSaveResult> UpdateAsync(int draftId, ClinicScheduleInput input, CancellationToken cancellationToken);

    /// <summary>Step 3's part of GET .../drafts/{id}; null when the draft isn't visible.</summary>
    Task<ClinicScheduleView?> GetAsync(int draftId, CancellationToken cancellationToken);
}

/// <summary>
/// Data access for Step 3, always within the current client; drafts are limited to the current user's own.
/// Implemented in Infrastructure (Module 2).
/// </summary>
public interface IClinicScheduleStore
{
    /// <summary>The draft's Step 1 and 2 facts; null when the draft doesn't exist in the client or is another user's.</summary>
    Task<DraftScheduleFacts?> GetDraftFactsAsync(int draftId, CancellationToken cancellationToken);

    /// <summary>A clinic of the client, whatever its status; null when it doesn't exist in the client.</summary>
    Task<ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken);

    /// <summary>
    /// The active, accredited clinics of the client that offer every one of <paramref name="serviceTypeIds"/>, by name.
    /// </summary>
    Task<IReadOnlyList<ClinicFacts>> ListOfferedClinicsAsync(IReadOnlyCollection<int> serviceTypeIds, CancellationToken cancellationToken);

    /// <summary>
    /// Bookings (requests past Draft) at the clinics from <paramref name="from"/> to <paramref name="to"/> inclusive,
    /// not counting <paramref name="excludeDraftId"/>.
    /// </summary>
    Task<SlotBookings> CountBookingsAsync(
        IReadOnlyCollection<int> clinicIds, DateOnly from, DateOnly to, int? excludeDraftId, CancellationToken cancellationToken);

    /// <summary>Saves the values if the draft still has <paramref name="version"/>.</summary>
    Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, Domain.Medical.ClinicScheduleDetails details, CancellationToken cancellationToken);

    /// <summary>The draft's saved Step 3 values; null when the draft isn't visible.</summary>
    Task<StoredClinicSchedule?> GetStoredAsync(int draftId, CancellationToken cancellationToken);
}

/// <summary>Runs the Step 3 rules in the requested mode, then hands valid values to the store.</summary>
public sealed class ClinicScheduleDraftService(IClinicScheduleStore store, TimeProvider clock, ClinicScheduleSettings settings)
    : IClinicScheduleDrafts
{
    public async Task<ClinicScheduleSaveResult> UpdateAsync(int draftId, ClinicScheduleInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var parsed = ClinicScheduleValidator.CheckShape(input, errors);
        if (parsed is null)
        {
            return new ClinicScheduleSaveResult(DraftSaveResult.Invalid(errors), []);
        }

        var draft = await store.GetDraftFactsAsync(draftId, cancellationToken);
        if (draft is null)
        {
            return new ClinicScheduleSaveResult(new DraftSaveResult(DraftSaveOutcome.NotFound), []);
        }

        var clinic = parsed.ClinicId is int clinicId ? await store.GetClinicAsync(clinicId, cancellationToken) : null;
        var bookings = 0;
        if (parsed.Mode == ClinicScheduleMode.Advance && clinic is not null && parsed.AppointmentDate is { } date)
        {
            var counted = await store.CountBookingsAsync([clinic.Id], date, date, draftId, cancellationToken);
            bookings = counted.Count(clinic.Id, date, parsed.AppointmentStartTime!.Value);
        }

        var check = ClinicScheduleValidator.Check(
            parsed, new ClinicScheduleFacts(draft, clinic, bookings), clock.GetUtcNow(), settings, errors);
        if (check.Details is null)
        {
            return new ClinicScheduleSaveResult(DraftSaveResult.Invalid(errors), check.Warnings);
        }

        var outcome = await store.UpdateAsync(draftId, input.Version!.Value, check.Details, cancellationToken);
        return new ClinicScheduleSaveResult(new DraftSaveResult(outcome.Outcome, outcome.Saved), check.Warnings);
    }

    public async Task<ClinicScheduleView?> GetAsync(int draftId, CancellationToken cancellationToken)
    {
        var stored = await store.GetStoredAsync(draftId, cancellationToken);
        return stored is null ? null : ViewOf(stored, clock.GetUtcNow(), settings);
    }

    /// <summary>The view of saved Step 3 values: warnings and completeness are worked out now, not stored.</summary>
    public static ClinicScheduleView ViewOf(StoredClinicSchedule stored, DateTimeOffset now, ClinicScheduleSettings settings)
    {
        var parsed = new ParsedClinicSchedule(
            ClinicScheduleMode.Advance, stored.Clinic?.Id, stored.AppointmentDate, stored.AppointmentStartTime, stored.ScheduleWarningsAcknowledged);
        var facts = new ClinicScheduleFacts(stored.Draft, stored.Clinic, 0);
        var warnings = stored.AppointmentDate is { } date
            ? ScheduleWarnings.For(date, stored.Draft.WarningFacts, settings.MinDaysBeforeJoining)
            : [];

        return new ClinicScheduleView(
            stored.Clinic?.Reference,
            stored.AppointmentDate,
            stored.AppointmentStartTime is { } time ? ClinicScheduleFormats.FormatTime(time) : null,
            stored.AppointmentTimeZoneId,
            stored.ScheduleWarningsAcknowledged,
            warnings,
            stored.Clinic is not null && ClinicScheduleValidator.IsComplete(parsed, facts, now, settings));
    }
}

/// <summary>GET .../lookups/clinics/{id}/availability: every day of the month with its status.</summary>
/// <param name="Month"><c>yyyy-MM</c>.</param>
public sealed record MonthAvailabilityView(string Month, IReadOnlyList<DayAvailabilityView> Days);

/// <param name="Status"><c>available</c>, <c>full</c>, <c>closed</c>, <c>past</c> or <c>unavailable</c>.</param>
public sealed record DayAvailabilityView(DateOnly Date, string Status);

/// <summary>GET .../lookups/clinics/{id}/slots: the day's slots; empty when the clinic is closed.</summary>
public sealed record DaySlotsView(DateOnly Date, IReadOnlyList<SlotView> Slots);

/// <param name="StartTime"><c>HH:mm</c> on the clinic's clock.</param>
/// <param name="Status"><c>available</c>, <c>full</c> or <c>past</c>.</param>
public sealed record SlotView(string StartTime, string Status);

/// <summary>
/// The calendar and slots of an offered clinic (Step 3). With a draft id, the draft's joining date limits the days
/// and its own booking isn't counted. Implemented by <see cref="ClinicAvailabilityService"/>.
/// </summary>
public interface IClinicAvailability
{
    /// <summary>Null when the clinic isn't offered in the client, or the draft isn't the caller's (404).</summary>
    Task<MonthAvailabilityView?> GetMonthAsync(int clinicId, DateOnly firstOfMonth, int? draftId, CancellationToken cancellationToken);

    /// <summary>Null when the clinic isn't offered in the client, or the draft isn't the caller's (404).</summary>
    Task<DaySlotsView?> GetSlotsAsync(int clinicId, DateOnly date, int? draftId, CancellationToken cancellationToken);
}

/// <summary>Availability from the clinic's calendar and the bookings counted by the store (section 12.3).</summary>
public sealed class ClinicAvailabilityService(IClinicScheduleStore store, TimeProvider clock) : IClinicAvailability
{
    public async Task<MonthAvailabilityView?> GetMonthAsync(int clinicId, DateOnly firstOfMonth, int? draftId, CancellationToken cancellationToken)
    {
        var context = await LoadAsync(clinicId, draftId, cancellationToken);
        if (context is null)
        {
            return null;
        }

        var (clinic, joiningDate) = context.Value;
        var last = firstOfMonth.AddMonths(1).AddDays(-1);
        var bookings = await store.CountBookingsAsync([clinic.Id], firstOfMonth, last, draftId, cancellationToken);
        var now = LocalNow.In(clinic.Calendar.TimeZoneId, clock.GetUtcNow());
        var days = ClinicAvailabilityCalculator.Month(clinic.Id, clinic.Calendar, firstOfMonth, bookings, now, joiningDate)
            .Select(d => new DayAvailabilityView(d.Date, ClinicAvailabilityCalculator.Name(d.Status)))
            .ToList();
        return new MonthAvailabilityView(firstOfMonth.ToString(ClinicScheduleFormats.Month, System.Globalization.CultureInfo.InvariantCulture), days);
    }

    public async Task<DaySlotsView?> GetSlotsAsync(int clinicId, DateOnly date, int? draftId, CancellationToken cancellationToken)
    {
        var context = await LoadAsync(clinicId, draftId, cancellationToken);
        if (context is null)
        {
            return null;
        }

        var (clinic, _) = context.Value;
        var bookings = await store.CountBookingsAsync([clinic.Id], date, date, draftId, cancellationToken);
        var now = LocalNow.In(clinic.Calendar.TimeZoneId, clock.GetUtcNow());
        var slots = ClinicAvailabilityCalculator.Slots(clinic.Id, clinic.Calendar, date, bookings, now)
            .Select(s => new SlotView(ClinicScheduleFormats.FormatTime(s.StartTime), ClinicAvailabilityCalculator.Name(s.Status)))
            .ToList();
        return new DaySlotsView(date, slots);
    }

    private async Task<(ClinicFacts Clinic, DateOnly? JoiningDate)?> LoadAsync(int clinicId, int? draftId, CancellationToken cancellationToken)
    {
        var clinic = await store.GetClinicAsync(clinicId, cancellationToken);
        if (clinic is not { IsOffered: true })
        {
            return null;
        }

        if (draftId is not int id)
        {
            return (clinic, null);
        }

        var draft = await store.GetDraftFactsAsync(id, cancellationToken);
        return draft is null ? null : (clinic, draft.WarningFacts.JoiningDate);
    }
}
