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
    public const string CancellationDetails = "cancellationDetails";

    // Added with the Clinic Scheduled stage (section 10.4).
    public const string ClinicScheduleDetails = "clinicScheduleDetails";
    public const string ScheduledProcedures = "scheduledProcedures";

    // Added with the Medical Examination stage (section 11.3).
    public const string ExaminationProgress = "examinationProgress";

    // Added with the Results & Clearance stage (section 12.3).
    public const string ResultsClearanceDetails = "resultsClearanceDetails";
    public const string ExaminationResults = "examinationResults";

    // Added with the Fit-to-Work / Final stage (section 13.3). The summary and the documents reuse the
    // examinationResults and stageDocuments data under their own types, so the browser titles them for this stage.
    public const string FinalDetails = "finalDetails";
    public const string ExaminationSummary = "examinationSummary";
    public const string FinalDocuments = "finalDocuments";

    public static readonly IReadOnlyList<string> All =
    [
        CreationDetails, InitiationSummary, RequestTimeline, InformationAtCreation, InitialDocuments, NextAction,
        ApprovalDetails, RequestedSchedule, SlaTurnaround, StageDocuments, RejectionDetails, CancellationDetails,
        ClinicScheduleDetails, ScheduledProcedures, ExaminationProgress,
        ResultsClearanceDetails, ExaminationResults,
        FinalDetails, ExaminationSummary, FinalDocuments,
    ];
}

/// <summary>Which sections each status shows, in order (section 9.5): three across, in two rows.</summary>
public static class OverviewLayouts
{
    public const string PendingApproval = "PendingApproval";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";
    public const string Scheduled = "Scheduled";
    public const string InProgress = "InProgress";
    public const string ResultsClearance = "ResultsClearance";
    public const string FitToWorkFinal = "FitToWorkFinal";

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
        // As Rejected: the request as it was raised, and who closed it and why (C6).
        [Cancelled] =
        [
            OverviewSectionTypes.CreationDetails, OverviewSectionTypes.InitiationSummary, OverviewSectionTypes.RequestTimeline,
            OverviewSectionTypes.InformationAtCreation, OverviewSectionTypes.InitialDocuments, OverviewSectionTypes.CancellationDetails,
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
        // One layout for the four outcomes: the cards and the Next Action differ by outcome and by what the viewer may see.
        [ResultsClearance] =
        [
            OverviewSectionTypes.ResultsClearanceDetails, OverviewSectionTypes.ExaminationResults, OverviewSectionTypes.RequestTimeline,
            OverviewSectionTypes.SlaTurnaround, OverviewSectionTypes.StageDocuments, OverviewSectionTypes.NextAction,
        ],
        // One layout for the three final outcomes (F10).
        [FitToWorkFinal] =
        [
            OverviewSectionTypes.FinalDetails, OverviewSectionTypes.ExaminationSummary, OverviewSectionTypes.RequestTimeline,
            OverviewSectionTypes.SlaTurnaround, OverviewSectionTypes.FinalDocuments, OverviewSectionTypes.NextAction,
        ],
    };

    /// <summary>
    /// A status's layout. Statuses without their own use the PendingApproval layout, which they show today; so does a
    /// Scheduled request without a confirmation record (S10), an InProgress one without a check-in record (M11), a
    /// ForReview one without a results record (R11), a Completed one without a finalization record (F10), and a
    /// Cancelled one without a cancellation record (C6).
    /// </summary>
    public static string For(
        MedicalRequestStage stage, bool scheduleConfirmed = false, bool checkedIn = false, bool hasResults = false, bool finalized = false,
        bool cancellationRecorded = false) => stage switch
    {
        MedicalRequestStage.Approved => Approved,
        MedicalRequestStage.Rejected => Rejected,
        MedicalRequestStage.Cancelled when cancellationRecorded => Cancelled,
        MedicalRequestStage.Scheduled when scheduleConfirmed => Scheduled,
        MedicalRequestStage.InProgress when checkedIn => InProgress,
        MedicalRequestStage.ForReview when hasResults => ResultsClearance,
        MedicalRequestStage.Completed when finalized && hasResults => FitToWorkFinal,
        _ => PendingApproval,
    };

    /// <summary>The request's layout.</summary>
    public static string For(RequestDetailData data) =>
        For(data.Stage, data.Confirmation is not null, data.Examination is not null, data.Results is not null, data.Finalization is not null,
            data.Cancellation is not null);
}

/// <param name="Type">One of <see cref="OverviewSectionTypes"/>.</param>
/// <param name="Data">The section's data, serialized by its own type.</param>
public sealed record OverviewSection(string Type, object Data);

/// <param name="Layout">One of <see cref="OverviewLayouts"/>.</param>
/// <param name="CrewMemberId">The crew member, as the access log's subject; not sent.</param>
/// <param name="ClinicalResultsRead">The answer holds per-test results or a restriction summary: the API logs it as a clinical read (section 12.3). Not sent.</param>
public sealed record RequestOverviewView(
    string Layout,
    IReadOnlyList<OverviewSection> Sections,
    [property: System.Text.Json.Serialization.JsonIgnore] int CrewMemberId,
    [property: System.Text.Json.Serialization.JsonIgnore] bool ClinicalResultsRead = false);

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

/// <param name="ElapsedDays">A5; null before approval. Once stopped (R6), the final turnaround.</param>
/// <param name="StoppedAt">Only once the results stopped the clock (R6).</param>
/// <param name="ActualDays">Only in the final layout (F7): the final turnaround.</param>
/// <param name="VarianceDays">Only in the final layout: actual − target, negative when faster.</param>
/// <param name="VariancePercent">Only in the final layout: |variance| / target × 100, a whole percent.</param>
public sealed record SlaTurnaroundView(
    SlaStatus Status,
    int TargetWorkingDays,
    decimal? ElapsedDays,
    SlaRemaining? Remaining,
    DateTimeOffset? StartedAt,
    DateOnly? DueDate,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? StoppedAt = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] decimal? ActualDays = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] decimal? VarianceDays = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? VariancePercent = null);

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
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Restricted = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Final = false);

public sealed record StageDocumentsSection(IReadOnlyList<StageDocumentView> Documents);

/// <param name="RejectedBy">The display name; null when that user no longer exists.</param>
public sealed record RejectionDetailsView(DateTimeOffset? RejectedAt, string? RejectedBy, string? Reason);

/// <summary>Who cancelled the request, when, from which status, and why (C6). The note is the canceller's own words, seen by everyone who opens the request.</summary>
/// <param name="CancelledBy">The display name; null when that user no longer exists.</param>
/// <param name="FromStatus">The status it was cancelled from.</param>
public sealed record CancellationDetailsView(
    DateTimeOffset CancelledAt,
    string? CancelledBy,
    [property: System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage? FromStatus,
    string ReasonCode,
    string Reason,
    string? Note);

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
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? WaiveReason = null,
    [property: System.Text.Json.Serialization.JsonIgnore] ProcedureResultData? Result = null);

/// <summary>
/// A test's recorded result (R4), read with the procedures. Never serialized with them: only the examinationResults
/// section sends it, and only with clinical access (R3).
/// </summary>
/// <param name="Name">The result code's name in the client; null for the evaluation (its code is the medical result).</param>
public sealed record ProcedureResultData(string Code, string? Name, ResultStatus Status);

/// <summary>
/// The Results &amp; Clearance Details card (section 12.3). Clinic and dates for every viewer; the outcome only with
/// view-clearance or clinical access; the restriction summary only with clinical access (R3). What the viewer may
/// not see is left out of the answer.
/// </summary>
/// <param name="ExamDate">The appointment date.</param>
/// <param name="ValidityMonths">Whole months from the release date to Valid Until, for "(1 year)"; null when not whole.</param>
/// <param name="CertificateDocumentId">The linked clearance certificate, for Download Clearance.</param>
/// <param name="RestrictionsApply">Fit with Restrictions, for a viewer who may see the outcome but not the restrictions.</param>
/// <param name="OutcomeRestricted">The viewer may not see the outcome.</param>
public sealed record ResultsClearanceDetailsView(
    ClinicContactView? Clinic,
    DateOnly? ExamDate,
    DateTimeOffset ReleasedAt,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] [property: System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<MedicalResult>))] MedicalResult? MedicalResult = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] [property: System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<MedicalClearance>))] MedicalClearance? Clearance = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateOnly? ValidUntil = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? ValidityMonths = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? CertificateDocumentId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? RestrictionSummary = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool RestrictionsApply = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool OutcomeRestricted = false);

/// <summary>
/// The Fit-to-Work / Final Details card (section 13.3, F8). Who finalized it, when, the receiving team and the closing
/// note for every viewer; the outcome, readiness and certificate only with view-clearance or clinical access (R3).
/// No restriction summary: the final card states readiness, not restrictions.
/// </summary>
/// <param name="FinalizedBy">The display name; null when that user no longer exists.</param>
/// <param name="FinalStatus"><c>cleared</c>, <c>cleared-with-restrictions</c> or <c>not-cleared</c>.</param>
/// <param name="ClearanceType">The request's purpose, e.g. "PEME (Pre-Employment Medical Examination)".</param>
/// <param name="ClearedOn">When the clinic released the results.</param>
/// <param name="Readiness">As shown (F5): <c>ready-for-onboarding</c>, <c>ready-with-restrictions</c>, <c>not-ready</c> or <c>expired</c>.</param>
/// <param name="Disposition">Only for Not Cleared: the disposition reason's name.</param>
/// <param name="OutcomeRestricted">The viewer may not see the outcome.</param>
public sealed record FinalDetailsView(
    DateTimeOffset FinalizedAt,
    string? FinalizedBy,
    string ReceivingTeam,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ClosingNote = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? FinalStatus = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ClearanceType = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ClearedOn = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateOnly? ValidUntil = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? ValidityMonths = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Readiness = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? CertificateDocumentId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Disposition = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool OutcomeRestricted = false);

/// <summary>One test's result as the examinationResults section sends it (R4): never a value, only a code.</summary>
/// <param name="Status">The procedure's status: Completed, Waived or Not Required.</param>
/// <param name="ResultCode">Only for Completed tests.</param>
public sealed record ExaminationResultView(
    int Id,
    string Name,
    [property: System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<ProcedureKind>))] ProcedureKind Kind,
    [property: System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<ProcedureStatus>))] ProcedureStatus Status,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ResultCode = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ResultName = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] [property: System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<ResultStatus>))] ResultStatus? ResultStatus = null);

/// <summary>
/// The Medical Examination Results card (section 12.3): every test with its result, only with clinical access.
/// Without it, <c>{ "restricted": true }</c> and nothing else: the results never reach the browser (R3).
/// </summary>
public sealed record ExaminationResultsSection(
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ExaminationResultView>? Procedures,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Restricted = false);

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
    public static RequestOverviewView Build(OverviewFacts facts) => Build(facts, OverviewLayouts.Sections[OverviewLayouts.For(facts.Data)]);

    /// <summary>The given sections instead of the layout's own, for the tracking tabs (medical-request-tracking.md, decision 6).</summary>
    public static RequestOverviewView Build(OverviewFacts facts, IReadOnlyList<string> types)
    {
        var layout = OverviewLayouts.For(facts.Data);
        var sla = RequestDetailBuilder.Sla(facts.Data, facts.Calendar, facts.Now);
        var sections = types
            .Select(type => new OverviewSection(type, Section(type, facts, sla, layout)))
            .ToList();
        var clinicalRead = sections.Any(s => s.Data is ExaminationResultsSection { Restricted: false }
                                             or ResultsClearanceDetailsView { RestrictionSummary: not null });
        return new RequestOverviewView(layout, sections, facts.Data.Crew.Id, clinicalRead);
    }

    /// <summary>Whether the sections show the request's documents.</summary>
    public static bool NeedsDocuments(IReadOnlyList<string> types) => types
        .Any(t => t is OverviewSectionTypes.InitialDocuments or OverviewSectionTypes.StageDocuments or OverviewSectionTypes.FinalDocuments);

    /// <summary>Whether the sections show the request's procedures.</summary>
    public static bool NeedsProcedures(IReadOnlyList<string> types) => types
        .Any(t => t is OverviewSectionTypes.ScheduledProcedures or OverviewSectionTypes.ExaminationProgress
            or OverviewSectionTypes.ExaminationResults or OverviewSectionTypes.ExaminationSummary);

    /// <summary>Whether the sections name who approved and with which roles.</summary>
    public static bool NeedsDeciderRoles(IReadOnlyList<string> types) => types.Contains(OverviewSectionTypes.ApprovalDetails);

    /// <summary>The user who made the decision this layout shows (approval details), if any.</summary>
    public static int? Decider(RequestDetailData data) => LastChange(data, MedicalRequestStage.Approved)?.ChangedBy;

    private static object Section(string type, OverviewFacts facts, SlaResult sla, string layout)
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
            OverviewSectionTypes.NextAction => NextAction(facts),
            OverviewSectionTypes.ApprovalDetails => ApprovalDetails(facts),
            OverviewSectionTypes.RequestedSchedule => RequestedSchedule(data),
            OverviewSectionTypes.SlaTurnaround => SlaTurnaround(sla, layout),
            OverviewSectionTypes.StageDocuments or OverviewSectionTypes.FinalDocuments => StageDocuments(facts),
            OverviewSectionTypes.RejectionDetails => RejectionDetails(facts),
            OverviewSectionTypes.CancellationDetails => CancellationDetails(facts),
            OverviewSectionTypes.ClinicScheduleDetails => ClinicScheduleDetails(facts),
            OverviewSectionTypes.ScheduledProcedures => new ScheduledProceduresSection(facts.Procedures ?? []),
            OverviewSectionTypes.ExaminationProgress => ExaminationProgressSection.From(facts.Procedures ?? []),
            OverviewSectionTypes.ResultsClearanceDetails => ResultsClearanceDetails(facts),
            OverviewSectionTypes.ExaminationResults or OverviewSectionTypes.ExaminationSummary => ExaminationResults(facts),
            OverviewSectionTypes.FinalDetails => FinalDetails(facts),
            _ => throw new InvalidOperationException($"No builder for the Overview section '{type}'."),
        };
    }

    /// <summary>The Next Action card, shared with the Request Details tab (medical-request-details-tab.md, Q9).</summary>
    public static NextActionView NextAction(OverviewFacts facts)
    {
        var data = facts.Data;
        return NextActionResolver.Resolve(
            data.Stage, facts.Viewer, facts.ApproverRoles, data.AppointmentDate, data.ClinicName,
            data.Confirmation is null ? null : new ConfirmedScheduleFacts(data.Purpose.Name, StartTime(data)),
            data.Examination is { } examination ? new ExaminationProgressFacts(examination.ProceduresFinished, examination.ProceduresToUpdate) : null,
            RequestDetailBuilder.Scheduling(data, facts.Now, facts.MaxReschedules),
            data.Results?.Clearance,
            FinalOutcome(facts));
    }

    /// <summary>The same card for a request in any status, also those whose layout doesn't show it (medical-request-tracking.md, section 4.2).</summary>
    public static SlaTurnaroundView SlaTurnaround(OverviewFacts facts) =>
        SlaTurnaround(RequestDetailBuilder.Sla(facts.Data, facts.Calendar, facts.Now), OverviewLayouts.For(facts.Data));

    /// <summary>The variance fields only in the final layout (F7); the other layouts answer as before.</summary>
    private static SlaTurnaroundView SlaTurnaround(SlaResult sla, string layout)
    {
        var view = new SlaTurnaroundView(sla.Status, sla.TargetWorkingDays, sla.ElapsedDays, sla.Remaining, sla.StartedAt, sla.DueDate, sla.StoppedAt);
        return layout == OverviewLayouts.FitToWorkFinal && SlaVarianceCalculator.Calculate(sla.ElapsedDays, sla.TargetWorkingDays) is { } variance
            ? view with { ActualDays = variance.ActualDays, VarianceDays = variance.VarianceDays, VariancePercent = variance.VariancePercent }
            : view;
    }

    /// <summary>
    /// A document linked to the results, or uploaded during Results &amp; Clearance, is Final (R12, F4); a restricted
    /// one doesn't say so, as it says nothing else.
    /// </summary>
    private static StageDocumentsSection StageDocuments(OverviewFacts facts) => new(facts.Documents
        .Select(d => ClinicalAccess.CanRead(d.Sensitivity, facts.Viewer)
            ? new StageDocumentView(d.Id, d.FileName, d.DocumentType, d.ContentType, d.SizeBytes, d.Stage, d.UploadedAt,
                Final: FinalDocuments.IsFinal(facts.Data.Results?.FinalDocumentIds.Contains(d.Id) == true, d.Stage))
            : new StageDocumentView(null, null, d.DocumentType, null, null, d.Stage, d.UploadedAt, Restricted: true))
        .ToList());

    /// <summary>A finalized request's outcome as its Next Action needs it (F11); null for any other request.</summary>
    private static FinalOutcomeFacts? FinalOutcome(OverviewFacts facts) =>
        facts.Data is { Stage: MedicalRequestStage.Completed, Finalization: { } finalization, Results: { } results }
        && FinalizationRules.CanFinalize(results.Clearance)
            ? new FinalOutcomeFacts(
                ClearanceReadinessResolver.Resolve(results.Clearance, results.ValidUntil, facts.Calendar.DateOf(facts.Now)),
                results.ValidUntil,
                finalization.ReceivingTeam)
            : null;

    /// <summary>The field-level access policy of R3 for the final card (F8): what the viewer may not see is left out.</summary>
    private static FinalDetailsView FinalDetails(OverviewFacts facts)
    {
        var data = facts.Data;
        var finalization = data.Finalization ?? throw new InvalidOperationException("The Fit-to-Work / Final layout needs a finalization record.");
        var results = data.Results ?? throw new InvalidOperationException("The Fit-to-Work / Final layout needs recorded results.");
        var finalizedBy = finalization.FinalizedBy is { } user && facts.UserNames.TryGetValue(user, out var name) ? name : null;
        var view = new FinalDetailsView(finalization.FinalizedAt, finalizedBy, finalization.ReceivingTeam, finalization.ClosingNote);
        if (!ClearanceAccess.CanSeeOutcome(facts.Viewer))
        {
            return view with { OutcomeRestricted = true };
        }

        return view with
        {
            FinalStatus = ClearanceReadinessResolver.FinalStatus(results.Clearance),
            ClearanceType = data.Purpose.Name,
            ClearedOn = results.ReleasedAt,
            ValidUntil = results.ValidUntil,
            ValidityMonths = ValidityMonths(results.ReleasedAt, results.ValidUntil, data.Schedule?.TimeZoneId),
            Readiness = ClearanceReadinessResolver.Code(
                ClearanceReadinessResolver.Resolve(results.Clearance, results.ValidUntil, facts.Calendar.DateOf(facts.Now))),
            CertificateDocumentId = results.CertificateDocumentId,
            Disposition = finalization.DispositionName,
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

    private static CancellationDetailsView CancellationDetails(OverviewFacts facts)
    {
        var cancellation = facts.Data.Cancellation ?? throw new InvalidOperationException("The Cancelled layout needs a cancellation record.");
        var change = LastChange(facts.Data, MedicalRequestStage.Cancelled);
        var cancelledBy = facts.UserNames.TryGetValue(cancellation.CancelledBy, out var name) ? name : null;
        return new CancellationDetailsView(cancellation.CancelledAt, cancelledBy, change?.FromStatus, cancellation.ReasonCode, cancellation.ReasonName, change?.Note);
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

    /// <summary>The field-level access policy of R3: what the viewer may not see is left out, not hidden.</summary>
    private static ResultsClearanceDetailsView ResultsClearanceDetails(OverviewFacts facts)
    {
        var data = facts.Data;
        var results = data.Results ?? throw new InvalidOperationException("The Results & Clearance layout needs recorded results.");
        var schedule = data.Schedule;
        var clinic = data.ClinicName is { } name
            ? new ClinicContactView(schedule?.ClinicId, name, schedule?.ClinicAddress, schedule?.ClinicCity, schedule?.ClinicPhone, schedule?.ClinicEmail)
            : null;
        if (!ClearanceAccess.CanSeeOutcome(facts.Viewer))
        {
            return new ResultsClearanceDetailsView(clinic, data.AppointmentDate, results.ReleasedAt, OutcomeRestricted: true);
        }

        var clinical = ClearanceAccess.CanSeeClinicalResults(facts.Viewer);
        var restricted = ClearanceRules.NeedsRestrictionSummary(results.MedicalResult);
        return new ResultsClearanceDetailsView(
            clinic,
            data.AppointmentDate,
            results.ReleasedAt,
            results.MedicalResult,
            results.Clearance,
            results.ValidUntil,
            ValidityMonths(results.ReleasedAt, results.ValidUntil, schedule?.TimeZoneId),
            results.CertificateDocumentId,
            clinical && restricted ? results.RestrictionSummary : null,
            RestrictionsApply: restricted && !clinical);
    }

    private static ExaminationResultsSection ExaminationResults(OverviewFacts facts)
    {
        if (!ClearanceAccess.CanSeeClinicalResults(facts.Viewer))
        {
            return new ExaminationResultsSection(null, Restricted: true);
        }

        return new ExaminationResultsSection((facts.Procedures ?? [])
            .Select(p => new ExaminationResultView(p.Id, p.Name, p.Kind, p.Status, p.Result?.Code, p.Result?.Name, p.Result?.Status))
            .ToList());
    }

    /// <summary>Whole months from the release date (on the clinic's clock) to Valid Until; null when not whole.</summary>
    public static int? ValidityMonths(DateTimeOffset releasedAt, DateOnly? validUntil, string? timeZoneId)
    {
        if (validUntil is not { } until)
        {
            return null;
        }

        var released = timeZoneId is not null ? LocalNow.In(timeZoneId, releasedAt).Today : DateOnly.FromDateTime(releasedAt.UtcDateTime);
        var months = ((until.Year - released.Year) * 12) + until.Month - released.Month;
        return months > 0 && released.AddMonths(months) == until ? months : null;
    }

    /// <summary>The requested slot's start, <c>HH:mm</c> on the clinic's clock.</summary>
    public static string? StartTime(RequestDetailData data) => data.Schedule?.StartTime?.ToString("HH:mm", CultureInfo.InvariantCulture);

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
        RequestWorkflow.Standing(data.History).LastOrDefault(h => h.ToStatus == to);

    private static string? Name(OverviewFacts facts, StatusChangeView? change) =>
        change?.ChangedBy is { } user && facts.UserNames.TryGetValue(user, out var name) ? name : null;
}
