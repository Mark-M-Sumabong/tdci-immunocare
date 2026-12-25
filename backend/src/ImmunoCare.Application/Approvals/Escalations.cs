using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// Escalations' rules (medical-request-actions.md, Part 2, decisions 10 to 12). Pure: the matrix, the calendar and the
// clock are passed in.

public static class EscalationFields
{
    public const string Level = "level";
    public const string Priority = "priority";
    public const string Text = "text";
    public const string Summary = "summary";
}

public static class EscalationCodes
{
    public const string NotRecipient = "not-recipient";

    /// <summary>Nobody but the requester would be told: the level's role has no active holder.</summary>
    public const string NoRecipients = "no-recipients";

    /// <summary>There is no higher level to move to.</summary>
    public const string TopLevel = "top-level";
    public const string AlreadyAcknowledged = "already-acknowledged";
    public const string Finished = "escalation-finished";
}

public static class EscalationMessages
{
    public const string UnknownField = "An escalation only has a level and a priority.";
    public const string Required = "Send the escalation's level and priority.";
    public const string ChooseLevel = "Choose an escalation level.";
    public const string ChoosePriority = "Choose Normal, High or Critical.";
    public const string SummaryRequired = "Summarize why this needs attention.";
    public const string NoteRequired = "Write a note.";
    public const string ResolutionRequired = "Summarize how it was resolved.";
}

/// <summary>The payload: the starting level (1 when left out) and the priority (Normal when left out).</summary>
public sealed record EscalationRequest(int Level, EscalationPriority Priority)
{
    public const int DefaultLevel = 1;

    public static EscalationRequest? Parse(JsonElement? payload, FieldErrors errors)
    {
        if (payload is not { ValueKind: JsonValueKind.Object } json)
        {
            errors.Add(ChangeRequestFields.Payload, EscalationMessages.Required);
            return null;
        }

        var level = DefaultLevel;
        var priority = EscalationPriority.Normal;
        foreach (var property in json.EnumerateObject())
        {
            var value = property.Value;
            if (value.ValueKind == JsonValueKind.Null && (property.Name is EscalationFields.Level or EscalationFields.Priority))
            {
                continue;
            }

            switch (property.Name)
            {
                case EscalationFields.Level when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number > 0:
                    level = number;
                    break;
                case EscalationFields.Level:
                    errors.Add(EscalationFields.Level, EscalationMessages.ChooseLevel);
                    break;
                case EscalationFields.Priority when value.ValueKind == JsonValueKind.String && Named(value.GetString()) is { } named:
                    priority = named;
                    break;
                case EscalationFields.Priority:
                    errors.Add(EscalationFields.Priority, EscalationMessages.ChoosePriority);
                    break;
                default:
                    errors.Add(ChangeRequestFields.Payload, EscalationMessages.UnknownField);
                    break;
            }
        }

        return errors.IsEmpty ? new EscalationRequest(level, priority) : null;
    }

    public static EscalationRequest Stored(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Parse(document.RootElement, new FieldErrors()) ?? throw new InvalidOperationException("A stored escalation can't be read.");
    }

    public string ToJson() => new JsonObject { [EscalationFields.Level] = Level, [EscalationFields.Priority] = Priority.ToString() }.ToJsonString();

    /// <summary>By name only: "1" isn't a priority.</summary>
    private static EscalationPriority? Named(string? text) =>
        Enum.GetValues<EscalationPriority>().Where(p => p.ToString() == text).Cast<EscalationPriority?>().FirstOrDefault();
}

/// <summary>Who has the escalation now, and by when they must answer: a copy of the level, taken when it was assigned.</summary>
/// <param name="Recipient">As an approval step, so the approval engine resolves who it is (decision 11).</param>
public sealed record EscalationAssignment(int Level, ApprovalStepSpec Recipient, IReadOnlyList<ApprovalStepSpec> Cc, DateTimeOffset AssignedAt, DateTimeOffset DueAt)
{
    /// <summary>The latest assignment; null for a draft.</summary>
    public static EscalationAssignment? Current(IEnumerable<EscalationEvent> events) =>
        events.Where(e => e.Assigns).OrderBy(e => e.Level).LastOrDefault() is { } e
            ? new EscalationAssignment(
                e.Level,
                EscalationRules.Step(e.Level, e.RecipientKind!.Value, e.RecipientRoleCode, e.RecipientUserId),
                [.. (e.CcRoleCodes ?? []).Select(code => EscalationRules.Step(e.Level, ApproverKind.Role, code, null))],
                e.ActedAt,
                e.DueAt!.Value)
            : null;

    /// <summary>
    /// Whether they may act on it. Never the requester, even when they hold the level's role: they may only withdraw it,
    /// as nobody approves their own change.
    /// </summary>
    public bool IsRecipient(Approver person, int? requester)
    {
        ArgumentNullException.ThrowIfNull(person);
        return person.UserId != requester && ApprovalEngine.Fits(Recipient, person);
    }
}

/// <summary>A risk while the escalation isn't resolved (decision 12). The browser has the text for its key.</summary>
/// <param name="Params">Dates and the vessel's name; never crew or clinical details.</param>
public sealed record EscalationRiskView(string Key, IReadOnlyDictionary<string, string> Params);

/// <summary>What the delay looks like now (decision 12). Null values: the request has no running SLA.</summary>
/// <param name="OriginalCompletion">The SLA's due date.</param>
/// <param name="DelayDays">Working days the projection is past the due date, one decimal, rounded up; 0 when it isn't.</param>
/// <param name="DelayPercent">The delay as a share of the SLA's target.</param>
public sealed record EscalationImpactView(
    DateOnly? OriginalCompletion,
    DateOnly? ProjectedCompletion,
    decimal? DelayDays,
    int? DelayPercent,
    int SlaTargetWorkingDays,
    IReadOnlyList<EscalationRiskView> Risks);

/// <summary>The risk keys (decision 12). Never rename one: the browser's texts use them.</summary>
public static class EscalationRisks
{
    public const string SlaBreach = "sla-breach";
    public const string DeploymentDelay = "deployment-delay";
    public const string ClinicSlotLost = "clinic-slot-lost";
}

public static class EscalationRules
{
    /// <summary>An appointment this close, still unconfirmed, may be lost (decision 12).</summary>
    public const int SlotLostWorkingDays = 2;

    public static ApprovalStepSpec Step(int level, ApproverKind kind, string? roleCode, int? userId) =>
        new(level, kind, roleCode, userId, ApprovalStepMode.AnyOne, ApprovalStepKind.Acknowledge, 0);

    public static ApprovalStepSpec Recipient(EscalationLevel level) => Step(level.Level, level.RecipientKind, level.RecipientRoleCode, level.RecipientUserId);

    public static EscalationLevel? Find(IEnumerable<EscalationLevel> matrix, int level) => matrix.SingleOrDefault(l => l.IsActive && l.Level == level);

    /// <summary>The next active level above; null at the top.</summary>
    public static EscalationLevel? Next(IEnumerable<EscalationLevel> matrix, int level) =>
        matrix.Where(l => l.IsActive && l.Level > level).MinBy(l => l.Level);

    /// <summary>In UTC, as it is stored.</summary>
    public static DateTimeOffset DueAt(EscalationLevel level, WorkingCalendar calendar, DateTimeOffset from) =>
        WorkingHours.Add(calendar, from, level.ResponseWorkingHours).ToUniversalTime();

    /// <summary>
    /// Not resolved by the deadline, acknowledged or not (decision 11): acknowledging doesn't stop the clock. On the
    /// deadline itself it isn't late yet.
    /// </summary>
    public static bool IsOverdue(ChangeRequestStatus status, DateTimeOffset dueAt, DateTimeOffset now) =>
        (status is ChangeRequestStatus.Open or ChangeRequestStatus.InReview) && now > dueAt;

    /// <summary>
    /// The original against the projected completion, and the risks (decision 12). The projection is the SLA tab's, or
    /// the appointment with the steps after it when that ends later: nobody is examined before their appointment.
    /// </summary>
    public static EscalationImpactView Impact(
        ReschedulableRequest request, IReadOnlyList<StepMedian> medians, SlaPerformanceSettings settings, WorkingCalendar calendar, DateTimeOffset now)
    {
        var slot = request.Slot;
        var sla = SlaCalculator.Calculate(
            SlaCalculator.FactsFor(slot.Stage, request.History, request.RequestedAt, completedAt: null, request.SlaTargetWorkingDays, request.ResultsRecordedAt), calendar, now);
        var timeline = SlaStepTimeline.Build(slot.Stage, request.RequestedAt, request.History, slot.AppointmentDate, request.CreatedAt, request.Steps, calendar, now);
        var stop = SlaProjectionCalculator.Project(sla, timeline, medians, settings, calendar, now)?.ProjectedStop;
        if (stop is { } projected && Appointment(slot) is { } appointment)
        {
            var afterwards = SlaProjectionCalculator.StopAfterExamination(timeline, medians, settings, calendar, appointment);
            stop = afterwards > projected ? afterwards : projected;
        }

        var risks = new List<EscalationRiskView>();
        decimal? delay = null;
        int? percent = null;
        if (stop is { } end && sla.DueDate is { } due)
        {
            var late = calendar.WorkingTimeInDays(calendar.StartOf(due.AddDays(1)), end);
            delay = Math.Ceiling(late * 10m) / 10m;
            percent = (int)Math.Round(delay.Value / sla.TargetWorkingDays * 100m, MidpointRounding.AwayFromZero);
            if (delay > 0m)
            {
                risks.Add(Risk(EscalationRisks.SlaBreach, ("due", Date(due)), ("projected", Date(calendar.DateOf(end)))));
            }

            if (slot.JoiningDate is { } joining && calendar.DateOf(end) > joining)
            {
                risks.Add(Risk(EscalationRisks.DeploymentDelay, ("vessel", request.VesselName ?? string.Empty), ("joining", Date(joining))));
            }
        }

        if (slot is { AppointmentDate: { } held, ScheduleConfirmed: false, Stage: MedicalRequestStage.PendingApproval or MedicalRequestStage.Approved or MedicalRequestStage.Scheduled }
            && calendar.WorkingDaysBetween(calendar.DateOf(now), held) <= SlotLostWorkingDays)
        {
            risks.Add(Risk(EscalationRisks.ClinicSlotLost, ("appointment", Date(held))));
        }

        return new EscalationImpactView(
            stop is null ? null : sla.DueDate, stop is { } s ? calendar.DateOf(s) : null, delay, percent, sla.TargetWorkingDays, risks);
    }

    /// <summary>The appointment still ahead of the examination, on the clinic's clock.</summary>
    private static DateTimeOffset? Appointment(SchedulingState slot)
    {
        if (slot.Stage is not (MedicalRequestStage.Approved or MedicalRequestStage.Scheduled)
            || slot is not { AppointmentDate: { } date, AppointmentStartTime: { } time, TimeZoneId: { } zoneId })
        {
            return null;
        }

        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, TimeZoneInfo.FindSystemTimeZoneById(zoneId).GetUtcOffset(local));
    }

    private static EscalationRiskView Risk(string key, params (string Name, string Value)[] values) =>
        new(key, values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal));

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The outbox message a level with <see cref="EscalationLevel.SendsOutboxEvent"/> writes. Ids and codes only.</summary>
public sealed record EscalationOpenedEvent(
    int RequestId, int ClientId, int ChangeRequestId, int Level, string? ReasonCode, string Priority, int By, DateTimeOffset At)
{
    public const string Type = "EscalationOpened";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, DecisionJson.Options));
}
