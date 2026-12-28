using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Request Full Details page (docs/architecture/medical-request-detail.md): what the store reads, what the API
// returns, and the service that turns one into the other with the rules in RequestDetailRules.cs and Sla.cs.

/// <summary>The facts the store reads for one request the viewer may open (decision 8).</summary>
/// <param name="CreatedBy">Who created it (the requester).</param>
/// <param name="SubmittedBy">Who submitted it; null for drafts and older data.</param>
/// <param name="PurposeSlaTargetWorkingDays">The purpose's SLA target; null uses the default.</param>
/// <param name="PackageTurnaroundWorkingDays">The package's typical turnaround, for the estimated completion.</param>
/// <param name="Schedule">The requested appointment's other details, for the Approved layout.</param>
/// <param name="Version">The request's concurrency token (frame change F1).</param>
/// <param name="EscalationLevel">The open escalation's level (medical-request-actions.md, Part 2, decision 11); null without one.</param>
/// <param name="ReopenedFrom">The cancelled request it was copied from (decision 16).</param>
/// <param name="ReopenedAs">The request copied from it.</param>
/// <param name="ReopenPending">A Reopen change request waits for approval.</param>
/// <param name="ReadOnly">The viewer opens it through their team or as view-all only (medical-request-tracking.md, T-3).</param>
public sealed record RequestDetailData(
    int Id,
    MedicalRequestStage Stage,
    string DraftNumber,
    string? SubmissionNumber,
    int? CreatedBy,
    int? SubmittedBy,
    CrewSummaryData Crew,
    NamedReference Purpose,
    int? PurposeSlaTargetWorkingDays,
    IReadOnlyList<NamedReference> Services,
    DeploymentSummaryView? Deployment,
    string RequestingUnit,
    MedicalRequestKind RequestType,
    string? RequestTypeOtherText,
    MedicalRequestPriority Priority,
    CoverageType? CoverageType,
    int? CompanySharePercent,
    DateTimeOffset? RequestedAt,
    DateOnly TargetCompletionDate,
    DateOnly? AppointmentDate,
    string? ClinicName,
    int? PackageTurnaroundWorkingDays,
    DateTimeOffset? CompletedAt,
    string? ReadinessSnapshot,
    IReadOnlyList<StatusChangeView> History,
    RequestedScheduleData? Schedule = null,
    uint Version = 0,
    ScheduleConfirmationData? Confirmation = null,
    ExaminationData? Examination = null,
    ResultsData? Results = null,
    FinalizationData? Finalization = null,
    CancellationData? Cancellation = null,
    ChangeRequestKind? PendingChange = null,
    int? EscalationLevel = null,
    RequestLinkView? ReopenedFrom = null,
    RequestLinkView? ReopenedAs = null,
    bool ReopenPending = false,
    bool ReadOnly = false)
{
    /// <summary>The viewer opens it only because a clarification was sent to them (medical-request-actions.md, X-20).</summary>
    public bool OnlyThroughClarification { get; init; }

    /// <summary>A clarification waits for the viewer's answer: the one thing a reader may still write, with its files.</summary>
    public bool AwaitsViewersAnswer { get; init; }
}

/// <summary>The other request of a reopened pair.</summary>
/// <param name="CanOpen">The viewer may open it; a draft is its creator's only.</param>
public sealed record RequestLinkView(int Id, string Number, bool CanOpen);

/// <summary>A cancellation made with Cancel (medical-request-actions.md, C6); a request cancelled before has none.</summary>
/// <param name="ReasonName">The reason's name, even if it was deactivated since; its code when the reason is gone.</param>
public sealed record CancellationData(DateTimeOffset CancelledAt, int CancelledBy, string ReasonCode, string ReasonName);

/// <summary>The requested appointment beyond its clinic name and date (section 9.4, <c>requestedSchedule</c>).</summary>
/// <param name="ClinicId">The clinic, for View Clinic Location (S8).</param>
/// <param name="ClinicPhone">For Contact Clinic (S8); null when the clinic has none.</param>
public sealed record RequestedScheduleData(
    string? ClinicAddress,
    string? ClinicCity,
    TimeOnly? StartTime,
    string? TimeZoneId,
    string? PackageName,
    int? ClinicId = null,
    string? ClinicPhone = null,
    string? ClinicEmail = null);

/// <summary>The clinic's confirmation (S3); only for a request confirmed with Confirm Schedule (S10).</summary>
public sealed record ScheduleConfirmationData(string? ReferenceNumber, DateTimeOffset ConfirmedAt, int? ConfirmedBy, int RescheduleCount);

/// <summary>The check-in and the procedures' progress (M3, M8); only for an InProgress request with a check-in record (M11).</summary>
/// <param name="ProceduresToUpdate">Its procedures but the evaluation: the ones Update Progress changes.</param>
/// <param name="ProceduresFinished">Of those, the ones Completed, Waived or Not Required.</param>
public sealed record ExaminationData(DateTimeOffset CheckedInAt, int? CheckedInBy, int ProceduresToUpdate, int ProceduresFinished);

/// <summary>
/// The recorded results and clearance (section 12); only for a ForReview or Completed request with a results record
/// (R11). The restriction summary is health data: the builders send it only with clinical access (R3).
/// </summary>
/// <param name="RecordedAt">When the results were recorded: the SLA stops here (R6).</param>
/// <param name="FinalDocumentIds">The documents linked as final (R12).</param>
/// <param name="CertificateDocumentId">The linked clearance certificate, if any.</param>
public sealed record ResultsData(
    MedicalResult MedicalResult,
    MedicalClearance Clearance,
    string? RestrictionSummary,
    DateTimeOffset ReleasedAt,
    DateOnly? ValidUntil,
    DateTimeOffset RecordedAt,
    int? RecordedBy,
    IReadOnlyList<int> FinalDocumentIds,
    int? CertificateDocumentId);

/// <summary>The finalization (section 13); only for a Completed request finalized with Finalize &amp; Release (F10).</summary>
/// <param name="DispositionName">The disposition reason's name in the client: only for Not Cleared.</param>
/// <param name="ReceivingTeam">The client's receiving team (F6), or its default.</param>
public sealed record FinalizationData(
    DateTimeOffset FinalizedAt,
    int? FinalizedBy,
    string? ClosingNote,
    string? DispositionName,
    string ReceivingTeam);

public sealed record CrewSummaryData(int Id, string FamilyName, string GivenName, string EmployeeNumber, string Position, bool IsActive);

/// <summary>A role that can approve: its code (to leave Administrator out) and its name in the client.</summary>
public sealed record ApproverRole(string Code, string Name);

/// <summary>An attachment included in the request at submission (decision 5).</summary>
public sealed record InitialDocumentView(int Id, string FileName, string DocumentType, string ContentType, long SizeBytes);

/// <summary>An included attachment as the store reads it, with when it was uploaded (section 9, A3) and its stage (S6).</summary>
/// <param name="Sensitivity">Its document type's (M6): a clinical one is only shown in full with the permission.</param>
/// <param name="UploadedBy">The user who uploaded it, for the Request Details tab; null when unknown.</param>
public sealed record RequestDocumentData(
    int Id,
    string FileName,
    string DocumentType,
    string ContentType,
    long SizeBytes,
    DateTimeOffset UploadedAt,
    string Stage = DocumentStage.RequestCreation,
    DocumentSensitivity Sensitivity = DocumentSensitivity.Standard,
    int? UploadedBy = null);

/// <summary>An included attachment's stored file. The storage key never leaves the server.</summary>
public sealed record IncludedDocumentFile(
    int Id, string FileName, string ContentType, long SizeBytes, string StorageKey, DocumentSensitivity Sensitivity = DocumentSensitivity.Standard);

/// <summary>A submitted request's document as GET .../documents/{attachmentId} reads it.</summary>
/// <param name="Content">The file; null when <paramref name="ClinicalRefused"/>.</param>
/// <param name="ClinicalRefused">A clinical document and the viewer can't read those (M6): 404, logged as a refusal.</param>
/// <param name="RequestId">For the refusal's log entry.</param>
/// <param name="CrewMemberId">For the refusal's log entry.</param>
public sealed record DocumentReadOutcome(AttachmentContent? Content, bool ClinicalRefused, int RequestId, int AttachmentId, int CrewMemberId);

/// <summary>Reads the detail page's data. Everything is scoped to the current client by the query filter.</summary>
public interface IRequestDetailStore
{
    /// <summary>
    /// The request, if the viewer may open it: one in their <see cref="Tracking.RequestScope.Accessible"/> scope, or their
    /// own draft (decision 8, X-7 and T-1). Null otherwise (the API answers 404). <see cref="RequestDetailData.ReadOnly"/>
    /// is set for those who only read it (T-3). The store completes the viewer's units.
    /// </summary>
    Task<RequestDetailData?> FindAsync(int requestId, Tracking.RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>The attachments marked "Include in request", in upload order. Call only for a request <see cref="FindAsync"/> returned.</summary>
    Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>One of those attachments; null when it isn't one of them. Call only for a request <see cref="FindAsync"/> returned.</summary>
    Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken);

    /// <summary>The request's procedures (S4, M4), in order, with the waive reason's name. Call only for a request <see cref="FindAsync"/> returned.</summary>
    Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>Display names of the given users of the client; unknown ids are left out.</summary>
    Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken);

    /// <summary>The client's roles holding <c>medical-requests.approve</c>.</summary>
    Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken);

    /// <summary>The names of the user's own roles in the client that hold <c>medical-requests.approve</c>, Administrator included.</summary>
    Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken);

    /// <summary>What the Request Details tab needs beyond <see cref="FindAsync"/>. Call only for a request it returned.</summary>
    Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>The current client's working calendar (time zone and holidays).</summary>
public interface IWorkingCalendars
{
    Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken);
}

/// <summary>The access log, read for decision 7: tab endpoints are audited only without a recent view.</summary>
public interface IRequestViewHistory
{
    /// <summary>
    /// Whether the signed-in user has a <c>medical-request.viewed</c> entry for this request (detail
    /// <c>request {id}: …</c>) within the last <paramref name="window"/>. False without a signed-in user or client.
    /// </summary>
    Task<bool> ViewedRecentlyAsync(int requestId, TimeSpan window, CancellationToken cancellationToken);
}

// ---- GET /api/medical-requests/{id} (section 3.1) ----

/// <param name="Employment"><c>Active</c> or <c>Inactive</c>.</param>
public sealed record CrewSummaryView(
    int Id,
    string DisplayName,
    string EmployeeNumber,
    string Initials,
    string Position,
    string? VesselName,
    string Employment);

public sealed record ServicePurposeView(string Purpose, IReadOnlyList<string> Services);

public sealed record DeploymentSummaryView(string VesselName, DateOnly JoiningDate);

/// <param name="WorkingDays">Working days from the submission date to the target date.</param>
public sealed record TargetCompletionView(DateOnly Date, int WorkingDays);

/// <param name="StartsAt">When the clock starts: always <c>approval</c> (decision 2).</param>
/// <param name="StoppedAt">Only once the results stopped the clock (R6): then <paramref name="ElapsedDays"/> is the final turnaround.</param>
public sealed record SlaView(
    SlaStatus Status,
    int TargetWorkingDays,
    string StartsAt,
    DateTimeOffset? StartedAt,
    DateOnly? DueDate,
    SlaRemaining? Remaining,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? StoppedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? ElapsedDays = null)
{
    public static SlaView From(SlaResult sla) =>
        new(sla.Status, sla.TargetWorkingDays, "approval", sla.StartedAt, sla.DueDate, sla.Remaining,
            sla.StoppedAt, sla.StoppedAt is null ? null : sla.ElapsedDays);
}

/// <summary>The outcome for the frame's chip and tracker label (R3): only with view-clearance or clinical access.</summary>
public sealed record OutcomeView(
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalResult>))] MedicalResult MedicalResult,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalClearance>))] MedicalClearance Clearance);

/// <param name="ActualAt">When it was reached; null until then.</param>
/// <param name="ExpectedOn">An expected date for a milestone not reached yet; never shown as done.</param>
public sealed record MilestoneView(string Key, MilestoneState State, DateTimeOffset? ActualAt, DateOnly? ExpectedOn);

/// <param name="PendingChange">The Edit, Reschedule, Cancellation or Reopen waiting for approval, to link to its page; left out without one.</param>
/// <param name="EscalationLevel">The open escalation's level, for the "Escalated (L2)" badge; left out without one.</param>
/// <param name="ReopenedFrom">The cancelled request it was copied from; left out for every other request.</param>
/// <param name="ReopenedAs">For a cancelled request, its copy; left out without one.</param>
/// <param name="ReadOnly">The viewer can read it and do nothing else (medical-request-tracking.md, T-3); left out otherwise.</param>
public sealed record RequestDetailView(
    int Id,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    string RequestNumber,
    string DraftNumber,
    CrewSummaryView Crew,
    ServicePurposeView ServicePurpose,
    DeploymentSummaryView? Deployment,
    DateTimeOffset? RequestedAt,
    TargetCompletionView TargetCompletion,
    SlaView Sla,
    IReadOnlyList<MilestoneView> Milestones,
    IReadOnlyList<RequestAction> AllowedActions,
    IReadOnlyList<string> VisibleTabs,
    uint Version,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OutcomeView? Outcome = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Closed = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Finalized = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull), JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestKind>))]
    ChangeRequestKind? PendingChange = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EscalationLevel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RequestLinkView? ReopenedFrom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RequestLinkView? ReopenedAs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ReadOnly = false);

/// <summary>A draft's answer: only enough for the client to open it in the wizard.</summary>
public sealed record DraftReferenceView(
    int Id,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    string DraftNumber);

/// <summary>Either the detail, or a draft to open in the wizard. (Not found is a null outcome.)</summary>
/// <param name="CrewMemberId">The crew member, as the access log's subject; not sent.</param>
public sealed record RequestDetailOutcome(RequestDetailView? Detail, DraftReferenceView? Draft, int CrewMemberId);

// ---- GET /api/medical-requests/{id}/overview (section 3.2) ----

public sealed record RequestTypeView(
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestKind>))] MedicalRequestKind Kind,
    string? OtherText);

public sealed record CreationDetailsView(
    string RequestNumber,
    DateTimeOffset? RequestedAt,
    string RequestedBy,
    RequestTypeView RequestType,
    string Purpose,
    string? VesselName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestPriority>))] MedicalRequestPriority Priority,
    CoverageView? Coverage);

public sealed record InitiationSummaryView(CalloutView Callout, IReadOnlyList<ChecklistItem> Checklist);

/// <summary>A Request Timeline (Workflow) item.</summary>
/// <param name="State"><c>completed</c>, <c>next</c>, <c>after-approval</c>, <c>pending</c> or <c>stopped</c>.</param>
/// <param name="By">Who did it: the requesting unit for the first step, then the user who made the change.</param>
public sealed record OverviewTimelineItem(string Key, string State, DateTimeOffset? At, DateOnly? ExpectedOn, string? By);

public sealed record InformationAtCreationView(
    string Purpose,
    TargetCompletionView TargetCompletion,
    int SlaTargetWorkingDays,
    string SlaStartsAt,
    SlaStatus SlaStatus,
    DateOnly? EstimatedCompletion);

/// <summary>What View Tracking takes from the detail page, read once (medical-request-tracking.md, section 4.2). Not an answer of its own.</summary>
public sealed record RequestTrackingParts(
    RequestDetailData Data,
    RequestViewerContext Viewer,
    RequestDetailView Frame,
    SlaTurnaroundView Sla,
    NextActionView NextAction,
    ProcessTrackingView Process);

/// <summary>The detail page's queries. Pure reads: the API writes the access log (decision 7).</summary>
public interface IRequestDetails
{
    /// <summary>The page frame, a draft reference, or null when the viewer can't open the request (404).</summary>
    Task<RequestDetailOutcome?> GetAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The Overview tab; null when the viewer can't open the request or it is a draft (404).</summary>
    Task<RequestOverviewView?> GetOverviewAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Overview cards that <paramref name="sections"/> chooses for the request, as this viewer gets them there. It must
    /// choose cards whose record the request has. Null as for <see cref="GetOverviewAsync(int, CancellationToken)"/>.
    /// </summary>
    Task<RequestOverviewView?> GetOverviewAsync(
        int requestId, Func<RequestDetailData, RequestViewerContext, IReadOnlyList<string>> sections, CancellationToken cancellationToken);

    /// <summary>The Request Details tab (medical-request-details-tab.md); null when the viewer can't open the request or it is a draft (404).</summary>
    Task<RequestDetailsTabView?> GetRequestDetailsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// The Documents tab with document verification (medical-request-detail.md, section 14); superseded documents are
    /// listed only with <paramref name="history"/>. Null when the viewer can't open the request or it is a draft (404).
    /// </summary>
    Task<DocumentsTabSectionsView?> GetDocumentsAsync(int requestId, bool history, CancellationToken cancellationToken);

    /// <summary>
    /// The Process Tracking tab (medical-request-detail.md, section 15). Null when the viewer can't open the request,
    /// it is a draft, or the tab isn't in the viewer's visible tabs (404).
    /// </summary>
    Task<ProcessTrackingView?> GetProcessTrackingAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// The page frame, the SLA and Next Action cards and Process Tracking, in any status, as this viewer gets them there.
    /// Null when the viewer can't open the request or it is a draft (404).
    /// </summary>
    Task<RequestTrackingParts?> GetTrackingPartsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// The SLA &amp; Performance tab (medical-request-detail.md, section 16). Null when the viewer can't open the request,
    /// it is a draft, or the tab isn't in the viewer's visible tabs (404). The company figures only with
    /// <c>medical-requests.view-sla-analytics</c>.
    /// </summary>
    Task<SlaTabView?> GetSlaAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// The Cost &amp; Coverage tab (medical-request-detail.md, section 17.3). A refusal, without reading the request, when
    /// the viewer lacks <c>medical-requests.view-cost</c>; null when they can't open the request, it is a draft, or the
    /// tab isn't in their visible tabs (404). Amounts come only from the stored snapshots, never worked out here (C2).
    /// </summary>
    Task<CostCoverageOutcome?> GetCostCoverageAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// A document's file (decision 5, S6): an attachment included in a submitted request the viewer can open. Null
    /// otherwise (404). A clinical document without the permission is refused (M6). A draft's files are served by
    /// Step 4's endpoint.
    /// </summary>
    Task<DocumentReadOutcome?> GetDocumentAsync(int requestId, int attachmentId, CancellationToken cancellationToken);
}

public sealed class RequestDetailService(
    IRequestDetailStore store,
    IDocumentsTabStore documentsTab,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    IFileStorage storage,
    SchedulingSettings scheduling,
    TimeProvider clock,
    IProcessTrackingStore processTracking,
    ISlaPerformanceStore slaPerformance,
    ICostCoverageStore costCoverage,
    ReopenSettings? reopening = null) : IRequestDetails
{
    public async Task<RequestDetailOutcome?> GetAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId, cancellationToken) is not var (data, viewer))
        {
            return null;
        }

        if (data.Stage == MedicalRequestStage.Draft)
        {
            return new RequestDetailOutcome(null, new DraftReferenceView(data.Id, data.Stage, data.DraftNumber), data.Crew.Id);
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var detail = RequestDetailBuilder.Detail(data, viewer, calendar, clock.GetUtcNow(), scheduling.MaxReschedules, reopening);
        return new RequestDetailOutcome(detail, null, data.Crew.Id);
    }

    public Task<RequestOverviewView?> GetOverviewAsync(int requestId, CancellationToken cancellationToken) =>
        GetOverviewAsync(requestId, (data, _) => OverviewLayouts.Sections[OverviewLayouts.For(data)], cancellationToken);

    public async Task<RequestOverviewView?> GetOverviewAsync(
        int requestId, Func<RequestDetailData, RequestViewerContext, IReadOnlyList<string>> sections, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId, cancellationToken) is not var (data, viewer) || data.Stage == MedicalRequestStage.Draft)
        {
            return null;
        }

        // Only what the sections show is read.
        var types = sections(data, viewer);
        var calendar = await calendars.GetAsync(cancellationToken);
        IReadOnlyList<RequestDocumentData> documents = OverviewBuilder.NeedsDocuments(types)
            ? await store.IncludedAttachmentsAsync(data.Id, cancellationToken)
            : [];
        IReadOnlyList<ScheduledProcedureView> procedures = OverviewBuilder.NeedsProcedures(types)
            ? await store.ProceduresAsync(data.Id, cancellationToken)
            : [];
        var names = await NamesAsync(ActorIds(data), cancellationToken);
        var approverRoles = ApproverRoleNames(await store.ApproverRolesAsync(cancellationToken));
        IReadOnlyList<string> deciderRoles = OverviewBuilder.NeedsDeciderRoles(types) && OverviewBuilder.Decider(data) is { } decider
            ? await store.UserApproverRolesAsync(decider, cancellationToken)
            : [];
        return OverviewBuilder.Build(
            new OverviewFacts(data, viewer, calendar, clock.GetUtcNow(), documents, names, approverRoles, deciderRoles, procedures, scheduling.MaxReschedules),
            types);
    }

    public async Task<RequestDetailsTabView?> GetRequestDetailsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId, cancellationToken) is not var (data, viewer) || data.Stage == MedicalRequestStage.Draft)
        {
            return null;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var documents = await store.IncludedAttachmentsAsync(data.Id, cancellationToken);
        var procedures = await store.ProceduresAsync(data.Id, cancellationToken);
        var extras = await store.RequestDetailsExtrasAsync(data.Id, cancellationToken);
        var names = await NamesAsync(ActorIds(data).Concat(RequestDetailsTabBuilder.NamedUsers(data, documents)), cancellationToken);
        var approverRoles = ApproverRoleNames(await store.ApproverRolesAsync(cancellationToken));
        var shared = new OverviewFacts(data, viewer, calendar, clock.GetUtcNow(), documents, names, approverRoles, [], procedures, scheduling.MaxReschedules);
        return RequestDetailsTabBuilder.Build(shared, extras);
    }

    public async Task<DocumentsTabSectionsView?> GetDocumentsAsync(int requestId, bool history, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId, cancellationToken) is not var (data, viewer) || data.Stage == MedicalRequestStage.Draft)
        {
            return null;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var documents = await documentsTab.DocumentsAsync(data.Id, cancellationToken);
        var requirements = await documentsTab.RequirementsAsync(data.Id, cancellationToken);
        var verifierRoles = await documentsTab.VerifierRolesAsync(cancellationToken);
        var names = await NamesAsync(ActorIds(data).Concat(DocumentsTabBuilder.NamedUsers(documents, requirements)), cancellationToken);
        var approverRoles = ApproverRoleNames(await store.ApproverRolesAsync(cancellationToken));

        // The timeline and Next Action are the Overview's; they read neither its documents nor its procedures.
        var shared = new OverviewFacts(data, viewer, calendar, clock.GetUtcNow(), [], names, approverRoles, [], null, scheduling.MaxReschedules);
        return DocumentsTabBuilder.Build(new DocumentsTabFacts(shared, currentUser.UserId!.Value, documents, requirements, verifierRoles, history));
    }

    public async Task<ProcessTrackingView?> GetProcessTrackingAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId, cancellationToken) is not var (data, viewer)
            || data.Stage == MedicalRequestStage.Draft
            || !RequestDetailTabs.Visible(viewer).Contains(RequestDetailTabs.ProcessTracking))
        {
            return null;
        }

        return await ProcessTrackingAsync(data, viewer, cancellationToken) is var (_, view) ? view : null;
    }

    public async Task<RequestTrackingParts?> GetTrackingPartsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId, cancellationToken) is not var (data, viewer)
            || data.Stage == MedicalRequestStage.Draft
            || await ProcessTrackingAsync(data, viewer, cancellationToken) is not var (shared, process))
        {
            return null;
        }

        return new RequestTrackingParts(
            data,
            viewer,
            RequestDetailBuilder.Detail(data, viewer, shared.Calendar, shared.Now, scheduling.MaxReschedules, reopening),
            OverviewBuilder.SlaTurnaround(shared),
            OverviewBuilder.NextAction(shared),
            process);
    }

    /// <summary>The tab with the facts it was built from; null for an unknown request.</summary>
    private async Task<(OverviewFacts Shared, ProcessTrackingView View)?> ProcessTrackingAsync(
        RequestDetailData data, RequestViewerContext viewer, CancellationToken cancellationToken)
    {
        if (await processTracking.ReadAsync(data.Id, cancellationToken) is not { } tracking)
        {
            return null;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var userIds = ProcessTrackingBuilder.NamedUsers(data).Distinct().ToList();
        var names = await NamesAsync(userIds, cancellationToken);
        var roles = userIds.Count == 0
            ? new Dictionary<int, IReadOnlyList<string>>()
            : await processTracking.UserRoleNamesAsync(userIds, cancellationToken);
        var approverRoles = ApproverRoleNames(await store.ApproverRolesAsync(cancellationToken));
        var shared = new OverviewFacts(data, viewer, calendar, clock.GetUtcNow(), [], names, approverRoles, [], null, scheduling.MaxReschedules);
        return (shared, ProcessTrackingBuilder.Build(new ProcessTrackingFacts(shared, tracking.DraftCreatedAt, ProcessSnapshotJson.Read(tracking.SnapshotSteps), roles, tracking.ChangeRequests)
        {
            Activities = tracking.Activities,
            Clarifications = tracking.Clarifications,
        }));
    }

    public async Task<SlaTabView?> GetSlaAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId, cancellationToken) is not var (data, viewer)
            || data.Stage == MedicalRequestStage.Draft
            || !RequestDetailTabs.Visible(viewer).Contains(RequestDetailTabs.Sla))
        {
            return null;
        }

        if (await processTracking.ReadAsync(data.Id, cancellationToken) is not { } tracking)
        {
            return null;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var settings = await slaPerformance.SettingsAsync(cancellationToken);
        var medians = await SlaAnalyticsReader.MediansAsync(slaPerformance, data.Purpose.Id, calendar, now, cancellationToken);

        // Section B is read only for viewers who may see it (S9). If the read fails, its sections are sent as errors.
        SlaAnalyticsFacts? analytics = null;
        if (viewer.CanViewSlaAnalytics)
        {
            try
            {
                analytics = await SlaAnalyticsReader.ReadAsync(slaPerformance, data.Purpose.Id, data.Schedule?.ClinicId, calendar, now, cancellationToken);
            }
            catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
            {
                analytics = null;
            }
        }

        return SlaTabBuilder.Build(new SlaTabFacts(
            data, viewer, calendar, now, tracking.DraftCreatedAt, ProcessSnapshotJson.Read(tracking.SnapshotSteps), settings, medians, analytics)
        {
            Clarifications = tracking.Clarifications,
        });
    }

    public async Task<CostCoverageOutcome?> GetCostCoverageAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is null)
        {
            return null;
        }

        // Checked first: without ViewCost nothing about the request is read, not even whether it exists (C6).
        if (!permissions.Has(Permissions.MedicalRequestsViewCost))
        {
            return CostCoverageOutcome.Refusal;
        }

        if (await FindAsync(requestId, cancellationToken) is not var (data, viewer)
            || data.Stage == MedicalRequestStage.Draft
            || !RequestDetailTabs.Visible(viewer).Contains(RequestDetailTabs.CostCoverage))
        {
            return null;
        }

        var estimates = await costCoverage.EstimatesAsync(data.Id, cancellationToken);
        var currency = (estimates.LastOrDefault(e => e.IsCurrent) ?? estimates.LastOrDefault())?.Currency ?? Currencies.Php;
        var benchmark = await costCoverage.BenchmarkAsync(data.Purpose.Id, currency, cancellationToken);
        return new CostCoverageOutcome(CostTabBuilder.Build(new CostTabFacts(data.Stage, estimates, benchmark, data.Crew.Id)), Refused: false);
    }

    public async Task<DocumentReadOutcome?> GetDocumentAsync(int requestId, int attachmentId, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId, cancellationToken) is not var (data, viewer) || data.Stage == MedicalRequestStage.Draft)
        {
            return null;
        }

        if (await store.IncludedAttachmentAsync(data.Id, attachmentId, cancellationToken) is not { } file)
        {
            return null;
        }

        if (!ClinicalAccess.CanRead(file.Sensitivity, viewer))
        {
            return new DocumentReadOutcome(null, ClinicalRefused: true, data.Id, file.Id, data.Crew.Id);
        }

        var key = file.StorageKey;
        var content = new AttachmentContent(
            data.Id, file.Id, data.Crew.Id, file.FileName, file.ContentType, file.SizeBytes,
            token => storage.OpenReadAsync(key, token));
        return new DocumentReadOutcome(content, ClinicalRefused: false, data.Id, file.Id, data.Crew.Id);
    }

    private async Task<(RequestDetailData Data, RequestViewerContext Viewer)?> FindAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return null;
        }

        var data = await store.FindAsync(requestId, Tracking.RequestScopeViewer.From(userId, permissions), cancellationToken);
        if (data is null)
        {
            return null;
        }

        return (data, ViewerFor(data, userId, permissions));
    }

    /// <summary>The viewer's flags for a request they may open; shared with the Audit Trail (RequestAuditTrailService).</summary>
    internal static RequestViewerContext ViewerFor(RequestDetailData data, int userId, ICurrentPermissions permissions)
    {
        var viewer = new RequestViewerContext(
            IsCreator: data.CreatedBy == userId,
            IsSubmitter: (data.SubmittedBy ?? data.CreatedBy) == userId,
            CanCreate: permissions.Has(Permissions.MedicalRequestsCreate),
            CanApprove: permissions.Has(Permissions.MedicalRequestsApprove),
            CanViewAuditTrail: permissions.Has(Permissions.MedicalRequestsViewAuditTrail),
            CanSchedule: permissions.Has(Permissions.MedicalRequestsSchedule),
            CanUploadDocuments: permissions.Has(Permissions.MedicalRequestsUploadDocuments),
            CanTrackExamination: permissions.Has(Permissions.MedicalRequestsTrackExamination),
            CanViewClinicalDocuments: permissions.Has(Permissions.MedicalRequestsViewClinicalDocuments),
            CanRecordResults: permissions.Has(Permissions.MedicalRequestsRecordResults),
            CanViewClearance: permissions.Has(Permissions.MedicalRequestsViewClearance),
            CanFinalize: permissions.Has(Permissions.MedicalRequestsFinalize),
            CanVerifyDocuments: permissions.Has(Permissions.MedicalRequestsVerifyDocuments),
            CanViewSlaAnalytics: permissions.Has(Permissions.MedicalRequestsViewSlaAnalytics),
            CanViewCost: permissions.Has(Permissions.MedicalRequestsViewCost),
            CanViewAccessLog: permissions.Has(Permissions.MedicalRequestsViewAccessLog),
            CanViewCommunication: permissions.Has(Permissions.MedicalRequestsViewCommunication),
            CanEdit: permissions.Has(Permissions.MedicalRequestsEdit),
            CanRequestReschedule: permissions.Has(Permissions.MedicalRequestsRequestReschedule),
            CanEscalate: permissions.Has(Permissions.MedicalRequestsEscalate),
            CanReopen: permissions.Has(Permissions.MedicalRequestsReopen),
            CanCancel: permissions.Has(Permissions.MedicalRequestsCancel));
        return data.OnlyThroughClarification ? viewer.AsAskedOnly()
            : data.ReadOnly ? viewer.AsReadOnly()
            : viewer;
    }

    /// <summary>The users who made a change the Overview and the timeline name.</summary>
    private static IEnumerable<int> ActorIds(RequestDetailData data) =>
        data.History.Where(h => h.ChangedBy is not null).Select(h => h.ChangedBy!.Value)
            .Concat(data.Confirmation?.ConfirmedBy is { } confirmedBy ? [confirmedBy] : [])
            .Concat(data.Examination?.CheckedInBy is { } checkedInBy ? [checkedInBy] : [])
            .Concat(data.Results?.RecordedBy is { } recordedBy ? [recordedBy] : [])
            .Concat(data.Finalization?.FinalizedBy is { } finalizedBy ? [finalizedBy] : [])
            .Concat(data.Cancellation?.CancelledBy is { } cancelledBy ? [cancelledBy] : []);

    private async Task<IReadOnlyDictionary<int, string>> NamesAsync(IEnumerable<int> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<int, string>() : await store.UserNamesAsync(ids, cancellationToken);
    }

    /// <summary>Administrator holds every permission by definition, so it doesn't name who approves.</summary>
    private static IReadOnlyList<string> ApproverRoleNames(IReadOnlyList<ApproverRole> roles) =>
        roles.Where(r => !string.Equals(r.Code, SystemRoles.Administrator, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Name)
            .Order(StringComparer.Ordinal)
            .ToList();
}

/// <summary>Turns the store's facts into the frame and the shared parts of the Overview (<see cref="OverviewBuilder"/>). Pure.</summary>
public static class RequestDetailBuilder
{
    /// <param name="maxReschedules">The reschedule limit (<see cref="SchedulingSettings.MaxReschedules"/>).</param>
    public static RequestDetailView Detail(
        RequestDetailData data,
        RequestViewerContext viewer,
        WorkingCalendar calendar,
        DateTimeOffset now,
        int maxReschedules = SchedulingSettings.DefaultMaxReschedules,
        ReopenSettings? reopening = null)
    {
        var sla = Sla(data, calendar, now);
        var milestones = RequestWorkflow.Build(data.Stage, data.RequestedAt, data.History, data.AppointmentDate)
            .Select(m => new MilestoneView(m.Key, m.State, m.ActualAt, m.ExpectedOn))
            .ToList();

        return new RequestDetailView(
            data.Id,
            data.Stage,
            data.SubmissionNumber ?? data.DraftNumber,
            data.DraftNumber,
            Crew(data),
            new ServicePurposeView(data.Purpose.Name, data.Services.Select(s => s.Name).ToList()),
            data.Deployment,
            data.RequestedAt,
            Target(data, calendar),
            SlaView.From(sla),
            milestones,
            RequestActionPolicy.Allowed(data.Stage, viewer, Scheduling(data, now, maxReschedules) with { Reopenable = Reopenable(data, calendar, reopening ?? new ReopenSettings(), now) }),
            RequestDetailTabs.Visible(viewer),
            data.Version,
            data.Results is { } results && ClearanceAccess.CanSeeOutcome(viewer) ? new OutcomeView(results.MedicalResult, results.Clearance) : null,
            Closed: MedicalRequest.IsClosed(data.Stage),
            Finalized: data.Finalization is not null,
            // A closed request takes only a reopening, so the two never meet.
            PendingChange: data.PendingChange ?? (data.ReopenPending ? ChangeRequestKind.Reopen : null),
            EscalationLevel: data.EscalationLevel,
            ReopenedFrom: data.ReopenedFrom,
            ReopenedAs: data.ReopenedAs,
            ReadOnly: data.ReadOnly);
    }

    private static bool Reopenable(RequestDetailData data, WorkingCalendar calendar, ReopenSettings settings, DateTimeOffset now) =>
        data is { Stage: MedicalRequestStage.Cancelled, ReopenPending: false, ReopenedAs: null, Cancellation.CancelledAt: var cancelledAt }
        && calendar.DateOf(now) <= ReopenRules.LastDay(cancelledAt, calendar, settings);

    /// <summary>What the scheduling and examination actions depend on (S12, M13).</summary>
    public static RequestSchedulingFacts Scheduling(RequestDetailData data, DateTimeOffset now, int maxReschedules)
    {
        var confirmed = data.Stage == MedicalRequestStage.Scheduled && data.Confirmation is not null;
        var dayReached = data is { AppointmentDate: { } date, Schedule.TimeZoneId: { } zone } && LocalNow.In(zone, now).Today >= date;
        var examination = data.Stage == MedicalRequestStage.InProgress ? data.Examination : null;
        return new RequestSchedulingFacts(
            confirmed,
            data.Confirmation?.RescheduleCount ?? 0,
            maxReschedules,
            dayReached,
            CheckedIn: examination is not null,
            HasProceduresToUpdate: examination?.ProceduresToUpdate > 0,
            TestsFinished: examination is not null && examination.ProceduresFinished >= examination.ProceduresToUpdate,
            HasResults: data.Stage == MedicalRequestStage.ForReview && data.Results is not null,
            Clearance: data.Stage == MedicalRequestStage.ForReview ? data.Results?.Clearance : null,
            ChangePending: data.PendingChange is not null,
            HasAppointment: data is { AppointmentDate: not null, Schedule: { ClinicId: not null, StartTime: not null } },
            ReschedulePending: data.PendingChange == ChangeRequestKind.Reschedule,
            EscalationOpen: data.EscalationLevel is not null);
    }

    /// <summary>The timeline card: the workflow milestones with who did each and the card's wording of their state.</summary>
    public static IReadOnlyList<OverviewTimelineItem> Timeline(RequestDetailData data, IReadOnlyDictionary<int, string> userNames) =>
        RequestWorkflow.Build(data.Stage, data.RequestedAt, data.History, data.AppointmentDate)
            .Select(m => new OverviewTimelineItem(
                m.Key,
                m.State switch
                {
                    MilestoneState.Completed => "completed",
                    MilestoneState.Current => "next",
                    MilestoneState.Stopped => "stopped",
                    _ when data.Stage == MedicalRequestStage.PendingApproval && m.Key == RequestMilestones.ClinicScheduled => "after-approval",
                    _ => "pending",
                },
                m.ActualAt,
                m.ExpectedOn,
                m.State != MilestoneState.Completed
                    ? null
                    : m.Key == RequestMilestones.Created
                        ? data.RequestingUnit
                        : m.ActorUserId is { } actor && userNames.TryGetValue(actor, out var name) ? name : null))
            .ToList();

    public static SlaResult Sla(RequestDetailData data, WorkingCalendar calendar, DateTimeOffset now) =>
        SlaCalculator.Calculate(
            SlaCalculator.FactsFor(data.Stage, data.History, data.RequestedAt, data.CompletedAt, data.PurposeSlaTargetWorkingDays, data.Results?.RecordedAt),
            calendar,
            now);

    /// <summary>
    /// With an appointment and the package's turnaround: the appointment plus the turnaround; otherwise, once the SLA
    /// has started, its due date; before approval, none (decision 2, item 7).
    /// </summary>
    public static DateOnly? EstimatedCompletion(RequestDetailData data, SlaResult sla, WorkingCalendar calendar)
    {
        if (data.Stage is MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled or MedicalRequestStage.Draft)
        {
            return null;
        }

        if (data.Stage == MedicalRequestStage.Completed && data.CompletedAt is { } completed)
        {
            return calendar.DateOf(completed);
        }

        if (data.Stage == MedicalRequestStage.PendingApproval)
        {
            return null;
        }

        if (data.AppointmentDate is { } appointment && data.PackageTurnaroundWorkingDays is int turnaround and > 0)
        {
            return calendar.AddWorkingDays(appointment, turnaround);
        }

        return sla.DueDate;
    }

    public static TargetCompletionView Target(RequestDetailData data, WorkingCalendar calendar)
    {
        var from = data.RequestedAt is { } requested ? calendar.DateOf(requested) : data.TargetCompletionDate;
        return new TargetCompletionView(data.TargetCompletionDate, calendar.WorkingDaysBetween(from, data.TargetCompletionDate));
    }

    internal static CrewSummaryView Crew(RequestDetailData data)
    {
        var crew = data.Crew;
        var initials = string.Concat(new[] { crew.GivenName, crew.FamilyName }
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => char.ToUpperInvariant(n.Trim()[0])));
        return new CrewSummaryView(
            crew.Id,
            $"{crew.FamilyName}, {crew.GivenName}",
            crew.EmployeeNumber,
            initials,
            crew.Position,
            data.Deployment?.VesselName,
            crew.IsActive ? "Active" : "Inactive");
    }
}

/// <summary>Who may read a document by its sensitivity (M6, R3): the one place this is decided.</summary>
public static class ClinicalAccess
{
    public static bool CanRead(DocumentSensitivity sensitivity, RequestViewerContext viewer) => sensitivity switch
    {
        DocumentSensitivity.Clinical => viewer.CanViewClinicalDocuments,
        DocumentSensitivity.Clearance => ClearanceAccess.CanSeeOutcome(viewer),
        _ => true,
    };
}

/// <summary>Who sees the outcome of the results (R3): the one place this is decided.</summary>
public static class ClearanceAccess
{
    /// <summary>The medical result, the clearance, its validity and the certificate: view-clearance, or clinical access, which includes it.</summary>
    public static bool CanSeeOutcome(RequestViewerContext viewer) => viewer.CanViewClearance || viewer.CanViewClinicalDocuments;

    /// <summary>The per-test results and the restriction summary.</summary>
    public static bool CanSeeClinicalResults(RequestViewerContext viewer) => viewer.CanViewClinicalDocuments;
}
