using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// The Reschedule kind's rules (medical-request-actions.md, Part 2, decisions 7 to 9). Pure: the clinic, the bookings,
// the calendar and the clock are passed in. The preview and the submission run the same impact check.

/// <summary>How one line of an impact check came out.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ImpactStatus>))]
public enum ImpactStatus
{
    [JsonStringEnumMemberName("pass")]
    Pass,

    [JsonStringEnumMemberName("warn")]
    Warn,

    /// <summary>The change can't be submitted.</summary>
    [JsonStringEnumMemberName("fail")]
    Fail,
}

/// <summary>One line of an impact check; the browser has the text for its key and status.</summary>
/// <param name="Params">Dates, counts and codes for the text; never names of people or amounts.</param>
public sealed record ImpactCheckView(string Key, ImpactStatus Status, IReadOnlyDictionary<string, string> Params);

public static class RescheduleFields
{
    public const string ClinicId = "clinicId";
    public const string AppointmentDate = "appointmentDate";
    public const string AppointmentStartTime = "appointmentStartTime";

    /// <summary>Not a field of the payload: the keys of the impact checks that failed.</summary>
    public const string Impact = "impact";
}

/// <summary>The impact check's keys (decision 9). Never rename one: the browser's texts use them.</summary>
public static class RescheduleChecks
{
    public const string Notice = "notice";
    public const string SlotAvailable = "slot-available";
    public const string JoiningDate = "joining-date";
    public const string SlaImpact = "sla-impact";
    public const string RescheduleCount = "reschedule-count";
    public const string ClinicChange = "clinic-change";
}

public static class RescheduleMessages
{
    public const string Required = "Send the new appointment.";
    public const string UnknownField = "A reschedule only changes the clinic, the date and the time.";
    public const string NoAppointment = "This request has no appointment to move.";
    public const string NoteRequired = "Explain the reason in a note.";
}

/// <summary>The payload: a new slot. The clinic is left out to keep the request's own.</summary>
public sealed record RescheduleChange(int? ClinicId, DateOnly? Date, TimeOnly? StartTime)
{
    /// <summary>Reads what was sent. A malformed value is a field error and null; a missing one is left null.</summary>
    public static RescheduleChange? Parse(JsonElement? payload, FieldErrors errors)
    {
        if (payload is not { ValueKind: JsonValueKind.Object } json)
        {
            errors.Add(ChangeRequestFields.Payload, RescheduleMessages.Required);
            return null;
        }

        int? clinicId = null;
        DateOnly? date = null;
        TimeOnly? time = null;
        foreach (var property in json.EnumerateObject())
        {
            var value = property.Value;
            var empty = value.ValueKind == JsonValueKind.Null;
            var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            switch (property.Name)
            {
                case RescheduleFields.ClinicId:
                    clinicId = value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var id) && id > 0 ? id : null;
                    if (clinicId is null && !empty)
                    {
                        errors.Add(RescheduleFields.ClinicId, ClinicScheduleValidator.ClinicUnavailable);
                    }

                    break;
                case RescheduleFields.AppointmentDate:
                    date = DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
                    if (date is null && !empty)
                    {
                        errors.Add(RescheduleFields.AppointmentDate, ClinicScheduleValidator.ChooseDate);
                    }

                    break;
                case RescheduleFields.AppointmentStartTime:
                    time = ClinicScheduleFormats.ParseTime(text);
                    if (time is null && !empty)
                    {
                        errors.Add(RescheduleFields.AppointmentStartTime, ClinicScheduleValidator.EnterValidTime);
                    }

                    break;
                default:
                    errors.Add(ChangeRequestFields.Payload, RescheduleMessages.UnknownField);
                    break;
            }
        }

        return errors.IsEmpty ? new RescheduleChange(clinicId, date, time) : null;
    }

    public string ToJson() => new JsonObject
    {
        [RescheduleFields.ClinicId] = ClinicId,
        [RescheduleFields.AppointmentDate] = Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        [RescheduleFields.AppointmentStartTime] = StartTime is { } time ? ClinicScheduleFormats.FormatTime(time) : null,
    }.ToJsonString();
}

/// <summary>The request as a reschedule, or an escalation's impact, finds it (Infrastructure, read inside the caller's unit of work).</summary>
/// <param name="Slot">Its status, appointment, services, joining date and count.</param>
/// <param name="CreatedAt">The draft's creation, for the step durations.</param>
/// <param name="Steps">The process snapshot; null uses the standard one.</param>
/// <param name="VesselName">The deployment's vessel, for an escalation's risks.</param>
/// <param name="ResultsRecordedAt">When the SLA stopped; no reschedule happens after it.</param>
public sealed record ReschedulableRequest(
    SchedulingState Slot,
    string? ClinicName,
    int PurposeId,
    int? SlaTargetWorkingDays,
    DateTimeOffset? RequestedAt,
    DateTimeOffset CreatedAt,
    IReadOnlyList<StatusChangeView> History,
    IReadOnlyList<ProcessStep>? Steps,
    string? VesselName = null,
    DateTimeOffset? ResultsRecordedAt = null)
{
    /// <summary>The slot it holds; null when there is nothing a reschedule can move (older data without an appointment or a confirmation).</summary>
    public AppointmentSlot? Held =>
        Slot is { ClinicId: { } clinic, AppointmentDate: { } date, AppointmentStartTime: { } time, TimeZoneId: not null }
        && (Slot.Stage == MedicalRequestStage.Approved || Slot.ScheduleConfirmed)
            ? new AppointmentSlot(clinic, date, time)
            : null;
}

public sealed record AppointmentSlot(int ClinicId, DateOnly Date, TimeOnly StartTime);

/// <summary>What the impact check needs besides the request.</summary>
/// <param name="Bookings">Other requests holding the new slot.</param>
public sealed record RescheduleImpactFacts(
    ReschedulableRequest Request,
    AppointmentSlot To,
    ClinicFacts Clinic,
    int Bookings,
    WorkingCalendar Calendar,
    IReadOnlyList<StepMedian> Medians,
    SlaPerformanceSettings Sla,
    SchedulingSettings Scheduling,
    DateTimeOffset Now);

public static class RescheduleRules
{
    public const string ReasonRequired = "Choose a reason.";
    public const string ReasonUnavailable = "This reason is not available.";
    public const string SameSlot = "Choose a different date, time or clinic.";

    /// <summary>The joining date warns from this many working days before it (decision 9).</summary>
    public const int JoiningWarningWorkingDays = 2;

    /// <summary>The first date the notice allows, on the client's calendar (decision 7).</summary>
    public static DateOnly EarliestDate(WorkingCalendar calendar, SchedulingSettings settings, DateTimeOffset now) =>
        calendar.AddWorkingDays(calendar.DateOf(now), settings.MinRescheduleNoticeWorkingDays);

    /// <summary>Every check of decision 9, in its order.</summary>
    public static IReadOnlyList<ImpactCheckView> Evaluate(RescheduleImpactFacts f) =>
        [Notice(f), Slot(f), Joining(f), SlaImpact(f), Count(f), ClinicChange(f)];

    public static bool CanSubmit(IEnumerable<ImpactCheckView> checks) => checks.All(c => c.Status != ImpactStatus.Fail);

    /// <summary>
    /// Whether an approved change can still take its slot (decision 8). The notice isn't asked again: it protects the
    /// clinic from late requests, and the approver has now decided. Null when it can, else the conflict's code.
    /// </summary>
    public static string? CannotTake(SlotCheck check) => check switch
    {
        SlotCheck.Ok => null,
        SlotCheck.Full or SlotCheck.Closed or SlotCheck.NotASlot or SlotCheck.TimePast or SlotCheck.DateInPast => SchedulingCodes.SlotTaken,
        _ => ChangeRequestCodes.CannotApply,
    };

    private static ImpactCheckView Notice(RescheduleImpactFacts f)
    {
        var earliest = EarliestDate(f.Calendar, f.Scheduling, f.Now);
        return Check(
            RescheduleChecks.Notice,
            f.To.Date < earliest ? ImpactStatus.Fail : ImpactStatus.Pass,
            ("days", Number(f.Scheduling.MinRescheduleNoticeWorkingDays)), ("earliest", Date(earliest)));
    }

    private static ImpactCheckView Slot(RescheduleImpactFacts f)
    {
        // The joining date has its own line, so it isn't asked here; an unavailable clinic is a field error before this.
        var check = RequestSlotRules.Check(
            f.Clinic, f.Request.Slot with { JoiningDate = null }, f.To.Date, f.To.StartTime, f.Bookings, f.Now, keepingHeldSlot: false, offerNeeded: false);
        var why = check switch
        {
            SlotCheck.Ok => null,
            SlotCheck.Full => "full",
            SlotCheck.DateInPast or SlotCheck.TimePast => "past",
            SlotCheck.NotASlot => "not-a-slot",
            _ => "closed",
        };
        return why is null
            ? Check(RescheduleChecks.SlotAvailable, ImpactStatus.Pass)
            : Check(RescheduleChecks.SlotAvailable, ImpactStatus.Fail, ("reason", why));
    }

    private static ImpactCheckView Joining(RescheduleImpactFacts f)
    {
        if (f.Request.Slot.JoiningDate is not { } joining)
        {
            return Check(RescheduleChecks.JoiningDate, ImpactStatus.Pass);
        }

        var days = f.Calendar.WorkingDaysBetween(f.To.Date, joining);
        var status = f.To.Date > joining ? ImpactStatus.Fail : days <= JoiningWarningWorkingDays ? ImpactStatus.Warn : ImpactStatus.Pass;
        return Check(RescheduleChecks.JoiningDate, status, ("joining", Date(joining)), ("days", Number(days)));
    }

    private static ImpactCheckView SlaImpact(RescheduleImpactFacts f)
    {
        var r = f.Request;
        var sla = SlaCalculator.Calculate(
            SlaCalculator.FactsFor(r.Slot.Stage, r.History, r.RequestedAt, completedAt: null, r.SlaTargetWorkingDays, resultsRecordedAt: null), f.Calendar, f.Now);
        if (sla.DueDate is not { } due)
        {
            return Check(RescheduleChecks.SlaImpact, ImpactStatus.Pass);
        }

        var timeline = SlaStepTimeline.Build(r.Slot.Stage, r.RequestedAt, r.History, f.To.Date, r.CreatedAt, r.Steps, f.Calendar, f.Now);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(f.Clinic.Calendar.TimeZoneId);
        var local = f.To.Date.ToDateTime(f.To.StartTime, DateTimeKind.Unspecified);
        var projected = SlaProjectionCalculator.StopAfterExamination(
            timeline, f.Medians, f.Sla, f.Calendar, new DateTimeOffset(local, zone.GetUtcOffset(local)));
        var late = f.Calendar.WorkingTimeInDays(f.Calendar.StartOf(due.AddDays(1)), projected);
        return Check(
            RescheduleChecks.SlaImpact,
            late > 0m ? ImpactStatus.Warn : ImpactStatus.Pass,
            ("projected", Date(f.Calendar.DateOf(projected))), ("due", Date(due)));
    }

    private static ImpactCheckView Count(RescheduleImpactFacts f)
    {
        var done = f.Request.Slot.RescheduleCount;
        var max = f.Scheduling.MaxReschedules;
        var status = done >= max ? ImpactStatus.Fail : done > 0 ? ImpactStatus.Warn : ImpactStatus.Pass;
        return Check(RescheduleChecks.RescheduleCount, status, ("count", Number(done)), ("max", Number(max)));
    }

    private static ImpactCheckView ClinicChange(RescheduleImpactFacts f) =>
        Check(RescheduleChecks.ClinicChange, f.To.ClinicId == f.Request.Slot.ClinicId ? ImpactStatus.Pass : ImpactStatus.Warn);

    private static ImpactCheckView Check(string key, ImpactStatus status, params (string Name, string Value)[] values) =>
        new(key, status, values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal));

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
