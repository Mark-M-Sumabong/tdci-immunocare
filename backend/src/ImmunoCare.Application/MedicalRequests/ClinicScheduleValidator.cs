using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// The Step 3 rules (docs/architecture/medical-request-draft.md, sections 12.8 and 12.10), in two passes like Steps 1
/// and 2:
/// <list type="number">
/// <item><see cref="CheckShape"/>: what can be decided from the input alone, the same in both modes.</item>
/// <item><see cref="Check"/>: references and, in advance mode, the clinic, the slot and the warnings, from facts the
/// store looked up and the clinic's clock.</item>
/// </list>
/// The frontend form applies the same rules.
/// </summary>
public static class ClinicScheduleValidator
{
    public const string ChooseMode = "Choose draft or advance.";
    public const string ChooseClinic = "Choose a clinic.";
    public const string ClinicUnavailable = "This clinic is not available.";
    public const string ClinicMissingServices = "This clinic does not offer all the selected services.";
    public const string ChooseDate = "Choose a date.";
    public const string EnterValidDate = "Enter a valid date.";
    public const string DateInPast = "The date is in the past.";
    public const string DateAfterJoining = "The date is after the crew member's joining date.";
    public const string ClinicClosed = "The clinic is closed on this date.";
    public const string ChooseTime = "Choose a time.";
    public const string EnterValidTime = "Enter a valid time.";
    public const string NotASlot = "Choose one of the clinic's time slots.";
    public const string SlotTaken = "This time is no longer available.";
    public const string AcknowledgeWarnings = "Review and acknowledge the schedule warnings.";
    public const string CompleteServiceCoverage = "Complete Service & Coverage first.";

    /// <summary>
    /// Checks everything that needs no data lookup: the mode, the version, the time's format, and that a date and a
    /// time come together and with a clinic. Returns the parsed values when there are no errors, else null.
    /// </summary>
    public static ParsedClinicSchedule? CheckShape(ClinicScheduleInput input, FieldErrors errors)
    {
        var mode = input.Mode switch
        {
            "draft" => ClinicScheduleMode.Draft,
            "advance" => ClinicScheduleMode.Advance,
            _ => (ClinicScheduleMode?)null,
        };
        if (mode is null)
        {
            errors.Add(ClinicScheduleFields.Mode, ChooseMode);
        }

        if (input.Version is null)
        {
            errors.Add(ClinicScheduleFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        if (input.ClinicId is <= 0)
        {
            errors.Add(ClinicScheduleFields.ClinicId, ClinicUnavailable);
        }

        TimeOnly? startTime = null;
        if (!string.IsNullOrWhiteSpace(input.AppointmentStartTime))
        {
            startTime = ClinicScheduleFormats.ParseTime(input.AppointmentStartTime);
            if (startTime is null)
            {
                errors.Add(ClinicScheduleFields.AppointmentStartTime, EnterValidTime);
            }
        }

        var hasTime = !string.IsNullOrWhiteSpace(input.AppointmentStartTime);
        if (input.AppointmentDate is not null && !hasTime)
        {
            errors.Add(ClinicScheduleFields.AppointmentStartTime, ChooseTime);
        }
        else if (input.AppointmentDate is null && hasTime)
        {
            errors.Add(ClinicScheduleFields.AppointmentDate, ChooseDate);
        }

        if ((input.AppointmentDate is not null || hasTime) && input.ClinicId is null)
        {
            errors.Add(ClinicScheduleFields.ClinicId, ChooseClinic);
        }

        return errors.IsEmpty
            ? new ParsedClinicSchedule(mode!.Value, input.ClinicId, input.AppointmentDate, startTime, input.ScheduleWarningsAcknowledged ?? false)
            : null;
    }

    /// <summary>
    /// Adds the errors the looked-up facts reveal (and, in advance mode, what is missing or not bookable). Returns the
    /// values to save and the schedule's warnings; the values are null when there are errors.
    /// </summary>
    /// <param name="now">The current instant; "today" and "past" are judged on the clinic's clock.</param>
    /// <param name="checkCapacity">False to skip slot capacity, for <see cref="IsComplete"/> (section 12.9).</param>
    public static ClinicScheduleCheck Check(
        ParsedClinicSchedule parsed,
        ClinicScheduleFacts facts,
        DateTimeOffset now,
        ClinicScheduleSettings settings,
        FieldErrors errors,
        bool checkCapacity = true)
    {
        var advance = parsed.Mode == ClinicScheduleMode.Advance;
        var draft = facts.Draft;
        var clinic = facts.Clinic is { } found && found.Id == parsed.ClinicId ? found : null;

        if (parsed.ClinicId is not null && clinic is null)
        {
            errors.Add(ClinicScheduleFields.ClinicId, ClinicUnavailable);
        }

        if (advance && !draft.ServiceCoverageComplete)
        {
            errors.Add(ClinicScheduleFields.ServiceTypeIds, CompleteServiceCoverage);
        }

        if (advance)
        {
            CheckAdvance(parsed, draft, clinic, facts.BookingsAtSlot, now, errors, checkCapacity);
        }

        var warnings = parsed.AppointmentDate is { } date
            ? ScheduleWarnings.For(date, draft.WarningFacts, settings.MinDaysBeforeJoining)
            : [];

        if (advance && warnings.Count > 0 && !parsed.WarningsAcknowledged)
        {
            errors.Add(ClinicScheduleFields.ScheduleWarningsAcknowledged, AcknowledgeWarnings);
        }

        if (!errors.IsEmpty)
        {
            return new ClinicScheduleCheck(null, warnings);
        }

        var details = new ClinicScheduleDetails(
            parsed.ClinicId,
            parsed.AppointmentDate,
            parsed.AppointmentStartTime,
            parsed.AppointmentDate is null ? null : clinic?.Calendar.TimeZoneId,
            parsed.WarningsAcknowledged && warnings.Count > 0);
        return new ClinicScheduleCheck(details, warnings);
    }

    /// <summary>
    /// Whether a draft's stored Step 3 values pass the advance rules except slot capacity, which is checked live on
    /// Next (<c>clinicScheduleComplete</c> in GET .../drafts/{id}).
    /// </summary>
    public static bool IsComplete(ParsedClinicSchedule stored, ClinicScheduleFacts facts, DateTimeOffset now, ClinicScheduleSettings settings) =>
        Check(stored with { Mode = ClinicScheduleMode.Advance }, facts, now, settings, new FieldErrors(), checkCapacity: false).Details is not null;

    private static void CheckAdvance(
        ParsedClinicSchedule parsed,
        DraftScheduleFacts draft,
        ClinicFacts? clinic,
        int bookingsAtSlot,
        DateTimeOffset now,
        FieldErrors errors,
        bool checkCapacity)
    {
        if (parsed.ClinicId is null)
        {
            errors.Add(ClinicScheduleFields.ClinicId, ChooseClinic);
        }
        else if (clinic is not null && !clinic.IsOffered)
        {
            errors.Add(ClinicScheduleFields.ClinicId, ClinicUnavailable);
        }
        else if (clinic is not null && draft.ServiceCoverageComplete && !Clinic.OffersAll(clinic.ServiceTypeIds, draft.SelectedServiceTypeIds))
        {
            errors.Add(ClinicScheduleFields.ClinicId, ClinicMissingServices);
        }

        if (parsed.AppointmentDate is not { } date)
        {
            errors.Add(ClinicScheduleFields.AppointmentDate, ChooseDate);
            errors.Add(ClinicScheduleFields.AppointmentStartTime, ChooseTime);
            return;
        }

        // Without a usable clinic there is no calendar to check the date and time against.
        if (clinic is null || errors.Has(ClinicScheduleFields.ClinicId))
        {
            return;
        }

        var calendar = clinic.Calendar;
        var clinicNow = LocalNow.In(calendar.TimeZoneId, now);
        var slots = calendar.SlotsOn(date);
        if (date < clinicNow.Today)
        {
            errors.Add(ClinicScheduleFields.AppointmentDate, DateInPast);
            return;
        }

        if (date > draft.WarningFacts.JoiningDate)
        {
            errors.Add(ClinicScheduleFields.AppointmentDate, DateAfterJoining);
            return;
        }

        if (slots.Count == 0)
        {
            errors.Add(ClinicScheduleFields.AppointmentDate, ClinicClosed);
            return;
        }

        var startTime = parsed.AppointmentStartTime!.Value;
        if (!slots.Contains(startTime))
        {
            errors.Add(ClinicScheduleFields.AppointmentStartTime, NotASlot);
            return;
        }

        var bookings = checkCapacity
            ? new SlotBookings(new Dictionary<(int, DateOnly, TimeOnly), int> { [(clinic.Id, date, startTime)] = bookingsAtSlot })
            : SlotBookings.None;
        if (ClinicAvailabilityCalculator.StatusOf(clinic.Id, calendar, date, startTime, bookings, clinicNow) != SlotStatus.Available)
        {
            errors.Add(ClinicScheduleFields.AppointmentStartTime, SlotTaken);
        }
    }
}

/// <summary>Step 3 input that passed <see cref="ClinicScheduleValidator.CheckShape"/>; references not yet checked.</summary>
public sealed record ParsedClinicSchedule(
    ClinicScheduleMode Mode,
    int? ClinicId,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime,
    bool WarningsAcknowledged);

/// <summary>The outcome of <see cref="ClinicScheduleValidator.Check"/>: the values to save (null on errors) and the warnings.</summary>
public sealed record ClinicScheduleCheck(ClinicScheduleDetails? Details, IReadOnlyList<ScheduleWarning> Warnings);

/// <summary>What Step 3's rules need from the draft's Steps 1 and 2.</summary>
/// <param name="SelectedServiceTypeIds">Step 2's selected service types.</param>
/// <param name="SelectedServiceNames">Their names, for the recommendation's checklist.</param>
/// <param name="ServiceCoverageComplete">Step 2 passes its advance rules (section 11.4).</param>
public sealed record DraftScheduleFacts(
    ScheduleWarningFacts WarningFacts,
    IReadOnlyList<int> SelectedServiceTypeIds,
    IReadOnlyList<string> SelectedServiceNames,
    bool ServiceCoverageComplete);

/// <summary>What the store found for a Step 3 save, all within the current client.</summary>
/// <param name="Clinic">The requested clinic, if one was requested and it exists in the client (any status).</param>
/// <param name="BookingsAtSlot">Requests past Draft at the requested clinic, date and time, not counting this draft.</param>
public sealed record ClinicScheduleFacts(DraftScheduleFacts Draft, ClinicFacts? Clinic, int BookingsAtSlot);
