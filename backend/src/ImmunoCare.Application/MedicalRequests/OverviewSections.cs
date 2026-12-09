using System.Globalization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The status-driven Overview (medical-request-detail.md, section 9): GET /{id}/overview answers a layout and its
// sections, each a type name and its data. The layouts are config; each section has one builder.

/// <summary>The Overview's section types (section 9.4). The browser has the same names as a union type.</summary>
public static class OverviewSectionTypes
{
    // Today's six cards, with their data unchanged (section 3.2).
    public const string CreationDetails = "creationDetails";
    public const string InitiationSummary = "initiationSummary";
    public const string RequestTimeline = "requestTimeline";
    public const string InformationAtCreation = "informationAtCreation";
    public const string InitialDocuments = "initialDocuments";
    public const string NextAction = "nextAction";

    // Added with the Approved stage.
    public const string ApprovalDetails = "approvalDetails";
    public const string RequestedSchedule = "requestedSchedule";
    public const string SlaTurnaround = "slaTurnaround";
    public const string StageDocuments = "stageDocuments";
    public const string RejectionDetails = "rejectionDetails";

    // Added with the Clinic Scheduled stage (section 10.4).
    public const string ClinicScheduleDetails = "clinicScheduleDetails";
    public const string ScheduledProcedures = "scheduledProcedures";

    // Added with the Medical Examination stage (section 11.3).
    public const string ExaminationProgress = "examinationProgress";

    public static readonly IReadOnlyList<string> All =
    [
        CreationDetails, InitiationSummary, RequestTimeline, InformationAtCreation, InitialDocuments, NextAction,
        ApprovalDetails, RequestedSchedule, SlaTurnaround, StageDocuments, RejectionDetails,
        ClinicScheduleDetails, ScheduledProcedures, ExaminationProgress,
    ];
}

/// <summary>Which sections each status shows, in order (section 9.5): three across, in two rows.</summary>
public static class OverviewLayouts
{
    public const string PendingApproval = "PendingApproval";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Scheduled = "Scheduled";
    public const string InProgress = "InProgress";

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Sections = new Dictionary<string, IReadOnlyList<string>>
    {
        [PendingApproval] =
        [
            OverviewSectionTypes.CreationDetails, OverviewSectionTypes.InitiationSummary, OverviewSectionTypes.RequestTimeline,
            OverviewSectionTypes.InformationAtCreation, OverviewSectionTypes.InitialDocuments, OverviewSectionTypes.NextAction,
        ],
        [Approved] =
        [
            OverviewSectionTypes.ApprovalDetails, OverviewSectionTypes.RequestedSchedule, OverviewSectionTypes.RequestTimeline,
            OverviewSectionTypes.SlaTurnaround, OverviewSectionTypes.StageDocuments, OverviewSectionTypes.NextAction,
        ],
        [Rejected] =
        [
            OverviewSectionTypes.CreationDetails, OverviewSectionTypes.InitiationSummary, OverviewSectionTypes.RequestTimeline,
            OverviewSectionTypes.InformationAtCreation, OverviewSectionTypes.InitialDocuments, OverviewSectionTypes.RejectionDetails,
        ],
        [Scheduled] =
        [
            OverviewSectionTypes.ClinicScheduleDetails, OverviewSectionTypes.ScheduledProcedures, OverviewSectionTypes.RequestTimeline,
            OverviewSectionTypes.SlaTurnaround, OverviewSectionTypes.StageDocuments, OverviewSectionTypes.NextAction,
        ],
        [InProgress] =
        [
            OverviewSectionTypes.ClinicScheduleDetails, OverviewSectionTypes.ExaminationProgress, OverviewSectionTypes.RequestTimeline,
            OverviewSectionTypes.SlaTurnaround, OverviewSectionTypes.StageDocuments, OverviewSectionTypes.NextAction,
        ],
    };

    /// <summary>
    /// A status's layout. Statuses without their own use the PendingApproval layout, which they show today; so does a
    /// Scheduled request without a confirmation record (S10), and an InProgress one without a check-in record (M11).
    /// </summary>
    public static string For(MedicalRequestStage stage, bool scheduleConfirmed = false, bool checkedIn = false) => stage switch
    {
        MedicalRequestStage.Approved => Approved,
        MedicalRequestStage.Rejected => Rejected,
        MedicalRequestStage.Scheduled when scheduleConfirmed => Scheduled,
        MedicalRequestStage.InProgress when checkedIn => InProgress,
        _ => PendingApproval,
    };

    /// <summary>The request's layout.</summary>
    public static string For(RequestDetailData data) => For(data.Stage, data.Confirmation is not null, data.Examination is not null);
}

/// <param name="Type">One of <see cref="OverviewSectionTypes"/>.</param>
/// <param name="Data">The section's data, serialized by its own type.</param>
public sealed record OverviewSection(string Type, object Data);

/// <param name="Layout">One of <see cref="OverviewLayouts"/>.</param>
/// <param name="CrewMemberId">The crew member, as the access log's subject; not sent.</param>
public sealed record RequestOverviewView(
    string Layout,
    IReadOnlyList<OverviewSection> Sections,
    [property: System.Text.Json.Serialization.JsonIgnore] int CrewMemberId);

// ---- Section data ----

public sealed record RequestTimelineSection(IReadOnlyList<OverviewTimelineItem> Items);

public sealed record InitialDocumentsSection(IReadOnlyList<InitialDocumentView> Documents);

/// <param name="ApprovedBy">The approver's display name; null when that user no longer exists.</param>
/// <param name="ApproverRoles">The approver's own roles holding <c>medical-requests.approve</c>, Administrator included (A6).</param>
public sealed record ApprovalDetailsView(DateTimeOffset? ApprovedAt, string? ApprovedBy, IReadOnlyList<string> ApproverRoles, string? Note);

public sealed record ClinicSummaryView(string Name, string? Address, string? City);

/// <param name="StartTime">The slot's start on the clinic's clock, <c>HH:mm</c>.</param>
/// <param name="Status">Always <c>requested</c> until the clinic confirms (the Clinic Scheduled task).</param>
public sealed record RequestedScheduleView(
    ClinicSummaryView? Clinic,
    DateOnly? Date,
    string? StartTime,
    string? TimeZoneId,
    string? PackageName,
    string Status);

/// <param name="ElapsedDays">A5; null before approval.</param>
public sealed record SlaTurnaroundView(
    SlaStatus Status,
    int TargetWorkingDays,
    decimal? ElapsedDays,
    SlaRemaining? Remaining,
    DateTimeOffset? StartedAt,
    DateOnly? DueDate);

/// <summary>
/// A document at the stage (S6). A clinical one the viewer can't read (M6) is left out of the details: no id, file
/// name, type of content or size, and <paramref name="Restricted"/> is true. Otherwise the fields are as before.
/// </summary>
/// <param name="Stage">The workflow stage the document belongs to (S6).</param>
public sealed record StageDocumentView(
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Id,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? FileName,
    string DocumentType,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ContentType,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? SizeBytes,
    string Stage,
    DateTimeOffset UploadedAt,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Restricted = false);

public sealed record StageDocumentsSection(IReadOnlyList<StageDocumentView> Documents);

/// <param name="RejectedBy">The display name; null when that user no longer exists.</param>
public sealed record RejectionDetailsView(DateTimeOffset? RejectedAt, string? RejectedBy, string? Reason);

/// <param name="Clinic">The confirmed clinic with its contact details (S8).</param>
/// <param name="AppointmentStartTime"><c>HH:mm</c> on the clinic's clock.</param>
/// <param name="ConfirmedBy">The display name; null when that user no longer exists.</param>
/// <param name="CheckedInAt">Only once checked in (M3); left out otherwise, so the Scheduled card is unchanged.</param>
/// <param name="CheckedInBy">Who recorded the check-in; the display name.</param>
public sealed record ClinicScheduleDetailsView(
    ClinicContactView? Clinic,
    DateOnly? AppointmentDate,
    string? AppointmentStartTime,
    string? TimeZoneId,
    string Purpose,
    CoverageView? Coverage,
    string? ReferenceNumber,
    DateTimeOffset? ConfirmedAt,
    string? ConfirmedBy,
    int RescheduleCount,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? CheckedInAt = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? CheckedInBy = null);

/// <param name="Id">The clinic, for View Clinic Location (S8).</param>
public sealed record ClinicContactView(int? Id, string Name, string? Address, string? City, string? Phone, string? Email);

/// <summary>One of the request's procedures (S4, M4): its name, kind and status, never a result.</summary>
/// <param name="Conditional">Done only when required: shown with "(if required)".</param>
/// <param name="CompletedAt">Only for Completed (left out otherwise).</param>
/// <param name="WaiveReason">Only for Waived: the reason's name (left out otherwise).</param>
public sealed record ScheduledProcedureView(
    int Id,
    string Name,
    [property: System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<ProcedureKind>))] ProcedureKind Kind,
    bool Conditional,
    [property: System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<ProcedureStatus>))] ProcedureStatus Status,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? CompletedAt = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? WaiveReason = null);

/// <summary>Empty without a package: the card says the clinic confirms the procedures at the visit.</summary>
public sealed record ScheduledProceduresSection(IReadOnlyList<ScheduledProcedureView> Procedures);

/// <summary>
/// The examination's progress (M4, section 11.3): every procedure with its status, and how many of those Update
/// Progress changes are finished. Empty without a package (M7).
/// </summary>
/// <param name="Done">Procedures Completed, Waived or Not Required, the evaluation not counted.</param>
/// <param name="Total">Procedures but the evaluation.</param>
public sealed record ExaminationProgressSection(IReadOnlyList<ScheduledProcedureView> Procedures, int Done, int Total)
{
    public static ExaminationProgressSection From(IReadOnlyList<ScheduledProcedureView> procedures)
    {
        var tests = procedures.Where(p => p.Kind != ProcedureKind.Evaluation).ToList();
        return new ExaminationProgressSection(procedures, tests.Count(p => ProcedureStatuses.IsFinished(p.Status)), tests.Count);
    }
}

/// <summary>Everything the Overview's sections are built from. The service loads only what the layout needs.</summary>
/// <param name="Documents">The included attachments; empty when the layout shows no documents.</param>
/// <param name="UserNames">Display names of the users in the history.</param>
/// <param name="ApproverRoles">The client's roles that can approve, without Administrator.</param>
/// <param name="DeciderRoles">The approving user's own approver roles, Administrator included; empty when not needed.</param>
/// <param name="Procedures">The request's procedures; empty when the layout doesn't show them.</param>
/// <param name="MaxReschedules">The reschedule limit, for the Next Action's "your turn".</param>
public sealed record OverviewFacts(
    RequestDetailData Data,
    RequestViewerContext Viewer,
    WorkingCalendar Calendar,
    DateTimeOffset Now,
    IReadOnlyList<RequestDocumentData> Documents,
    IReadOnlyDictionary<int, string> UserNames,
    IReadOnlyList<string> ApproverRoles,
    IReadOnlyList<string> DeciderRoles,
    IReadOnlyList<ScheduledProcedureView>? Procedures = null,
    int MaxReschedules = SchedulingSettings.DefaultMaxReschedules);

/// <summary>Builds the Overview: the status's layout, then one builder per section. Pure.</summary>
public static class OverviewBuilder
{
    public static RequestOverviewView Build(OverviewFacts facts)
    {
        var layout = OverviewLayouts.For(facts.Data);
        var sla = RequestDetailBuilder.Sla(facts.Data, facts.Calendar, facts.Now);
        var sections = OverviewLayouts.Sections[layout]
            .Select(type => new OverviewSection(type, Section(type, facts, sla)))
            .ToList();
        return new RequestOverviewView(layout, sections, facts.Data.Crew.Id);
    }

    /// <summary>The section types whose data needs the request's documents.</summary>
    public static bool NeedsDocuments(string layout) => OverviewLayouts.Sections[layout]
        .Any(t => t is OverviewSectionTypes.InitialDocuments or OverviewSectionTypes.StageDocuments);

    /// <summary>Whether the layout shows the request's procedures.</summary>
    public static bool NeedsProcedures(string layout) => OverviewLayouts.Sections[layout]
        .Any(t => t is OverviewSectionTypes.ScheduledProcedures or OverviewSectionTypes.ExaminationProgress);

    /// <summary>Whether the layout names who approved and with which roles.</summary>
    public static bool NeedsDeciderRoles(string layout) => OverviewLayouts.Sections[layout].Contains(OverviewSectionTypes.ApprovalDetails);

    /// <summary>The user who made the decision this layout shows (approval details), if any.</summary>
    public static int? Decider(RequestDetailData data) => LastChange(data, MedicalRequestStage.Approved)?.ChangedBy;

    private static object Section(string type, OverviewFacts facts, SlaResult sla)
    {
        var data = facts.Data;
        return type switch
        {
            OverviewSectionTypes.CreationDetails => new CreationDetailsView(
                data.SubmissionNumber ?? data.DraftNumber,
                data.RequestedAt,
                data.RequestingUnit,
                new RequestTypeView(data.RequestType, data.RequestTypeOtherText),
                data.Purpose.Name,
                data.Deployment?.VesselName,
                data.Priority,
                data.CoverageType is { } coverage ? new CoverageView(coverage, data.CompanySharePercent) : null),
            OverviewSectionTypes.InitiationSummary => new InitiationSummaryView(
                InitiationSummary.Callout(data.Stage, data.Purpose.Name, facts.ApproverRoles),
                InitiationSummary.Checklist(SubmissionReadinessSnapshot.FromJson(data.ReadinessSnapshot), data.Stage, data.History)),
            OverviewSectionTypes.RequestTimeline => new RequestTimelineSection(RequestDetailBuilder.Timeline(data, facts.UserNames)),
            OverviewSectionTypes.InformationAtCreation => new InformationAtCreationView(
                data.Purpose.Name,
                RequestDetailBuilder.Target(data, facts.Calendar),
                sla.TargetWorkingDays,
                "approval",
                sla.Status,
                RequestDetailBuilder.EstimatedCompletion(data, sla, facts.Calendar)),
            // A clinical document the viewer can't read is left out here; this card has no restricted row (M6).
            OverviewSectionTypes.InitialDocuments => new InitialDocumentsSection(facts.Documents
                .Where(d => d.Stage == DocumentStage.RequestCreation && ClinicalAccess.CanRead(d.Sensitivity, facts.Viewer))
                .Select(d => new InitialDocumentView(d.Id, d.FileName, d.DocumentType, d.ContentType, d.SizeBytes))
                .ToList()),
            OverviewSectionTypes.NextAction => NextActionResolver.Resolve(
                data.Stage, facts.Viewer, facts.ApproverRoles, data.AppointmentDate, data.ClinicName,
                data.Confirmation is null ? null : new ConfirmedScheduleFacts(data.Purpose.Name, StartTime(data)),
                data.Examination is { } examination ? new ExaminationProgressFacts(examination.ProceduresFinished, examination.ProceduresToUpdate) : null,
                RequestDetailBuilder.Scheduling(data, facts.Now, facts.MaxReschedules)),
            OverviewSectionTypes.ApprovalDetails => ApprovalDetails(facts),
            OverviewSectionTypes.RequestedSchedule => RequestedSchedule(data),
            OverviewSectionTypes.SlaTurnaround => new SlaTurnaroundView(
                sla.Status, sla.TargetWorkingDays, sla.ElapsedDays, sla.Remaining, sla.StartedAt, sla.DueDate),
            OverviewSectionTypes.StageDocuments => new StageDocumentsSection(facts.Documents
                .Select(d => ClinicalAccess.CanRead(d.Sensitivity, facts.Viewer)
                    ? new StageDocumentView(d.Id, d.FileName, d.DocumentType, d.ContentType, d.SizeBytes, d.Stage, d.UploadedAt)
                    : new StageDocumentView(null, null, d.DocumentType, null, null, d.Stage, d.UploadedAt, Restricted: true))
                .ToList()),
            OverviewSectionTypes.RejectionDetails => RejectionDetails(facts),
            OverviewSectionTypes.ClinicScheduleDetails => ClinicScheduleDetails(facts),
            OverviewSectionTypes.ScheduledProcedures => new ScheduledProceduresSection(facts.Procedures ?? []),
            OverviewSectionTypes.ExaminationProgress => ExaminationProgressSection.From(facts.Procedures ?? []),
            _ => throw new InvalidOperationException($"No builder for the Overview section '{type}'."),
        };
    }

    private static ApprovalDetailsView ApprovalDetails(OverviewFacts facts)
    {
        var change = LastChange(facts.Data, MedicalRequestStage.Approved);
        return new ApprovalDetailsView(change?.ChangedAt, Name(facts, change), facts.DeciderRoles, change?.Note);
    }

    private static RejectionDetailsView RejectionDetails(OverviewFacts facts)
    {
        var change = LastChange(facts.Data, MedicalRequestStage.Rejected);
        return new RejectionDetailsView(change?.ChangedAt, Name(facts, change), change?.Note);
    }

    private static ClinicScheduleDetailsView ClinicScheduleDetails(OverviewFacts facts)
    {
        var data = facts.Data;
        var schedule = data.Schedule;
        var confirmation = data.Confirmation;
        var confirmedBy = confirmation?.ConfirmedBy is { } user && facts.UserNames.TryGetValue(user, out var name) ? name : null;
        var examination = data.Examination;
        var checkedInBy = examination?.CheckedInBy is { } checker && facts.UserNames.TryGetValue(checker, out var checkerName) ? checkerName : null;
        return new ClinicScheduleDetailsView(
            data.ClinicName is { } clinic
                ? new ClinicContactView(schedule?.ClinicId, clinic, schedule?.ClinicAddress, schedule?.ClinicCity, schedule?.ClinicPhone, schedule?.ClinicEmail)
                : null,
            data.AppointmentDate,
            StartTime(data),
            schedule?.TimeZoneId,
            data.Purpose.Name,
            data.CoverageType is { } coverage ? new CoverageView(coverage, data.CompanySharePercent) : null,
            confirmation?.ReferenceNumber,
            confirmation?.ConfirmedAt,
            confirmedBy,
            confirmation?.RescheduleCount ?? 0,
            examination?.CheckedInAt,
            checkedInBy);
    }

    private static string? StartTime(RequestDetailData data) => data.Schedule?.StartTime?.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static RequestedScheduleView RequestedSchedule(RequestDetailData data)
    {
        var schedule = data.Schedule;
        return new RequestedScheduleView(
            data.ClinicName is { } clinic ? new ClinicSummaryView(clinic, schedule?.ClinicAddress, schedule?.ClinicCity) : null,
            data.AppointmentDate,
            schedule?.StartTime?.ToString("HH:mm", CultureInfo.InvariantCulture),
            schedule?.TimeZoneId,
            schedule?.PackageName,
            "requested");
    }

    private static StatusChangeView? LastChange(RequestDetailData data, MedicalRequestStage to) =>
        data.History.LastOrDefault(h => h.ToStatus == to);

    private static string? Name(OverviewFacts facts, StatusChangeView? change) =>
        change?.ChangedBy is { } user && facts.UserNames.TryGetValue(user, out var name) ? name : null;
}
