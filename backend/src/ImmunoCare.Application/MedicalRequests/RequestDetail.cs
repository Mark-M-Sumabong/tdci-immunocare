using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Request Full Details page (docs/architecture/medical-request-detail.md): what the store reads, what the API
// returns, and the service that turns one into the other with the rules in RequestDetailRules.cs and Sla.cs.

/// <summary>The facts the store reads for one request the viewer may open (decision 8).</summary>
/// <param name="CreatedBy">Who created it (the requester).</param>
/// <param name="SubmittedBy">Who submitted it; null for drafts and older data.</param>
/// <param name="PurposeSlaTargetWorkingDays">The purpose's SLA target; null uses the default.</param>
/// <param name="PackageTurnaroundWorkingDays">The package's typical turnaround, for the estimated completion.</param>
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
    IReadOnlyList<StatusChangeView> History);

public sealed record CrewSummaryData(int Id, string FamilyName, string GivenName, string EmployeeNumber, string Position, bool IsActive);

/// <summary>A role that can approve: its code (to leave Administrator out) and its name in the client.</summary>
public sealed record ApproverRole(string Code, string Name);

/// <summary>An attachment included in the request at submission (decision 5).</summary>
public sealed record InitialDocumentView(int Id, string FileName, string DocumentType, string ContentType, long SizeBytes);

/// <summary>An included attachment's stored file. The storage key never leaves the server.</summary>
public sealed record IncludedDocumentFile(int Id, string FileName, string ContentType, long SizeBytes, string StorageKey);

/// <summary>Reads the detail page's data. Everything is scoped to the current client by the query filter.</summary>
public interface IRequestDetailStore
{
    /// <summary>
    /// The request, if the viewer may open it (decision 8): a submitted request they created, or any submitted
    /// request when they can approve; a draft only if they created it. Null otherwise (the API answers 404).
    /// </summary>
    Task<RequestDetailData?> FindAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);

    /// <summary>The attachments marked "Include in request", in upload order. Call only for a request <see cref="FindAsync"/> returned.</summary>
    Task<IReadOnlyList<InitialDocumentView>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>One of those attachments; null when it isn't one of them. Call only for a request <see cref="FindAsync"/> returned.</summary>
    Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken);

    /// <summary>Display names of the given users of the client; unknown ids are left out.</summary>
    Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken);

    /// <summary>The client's roles holding <c>medical-requests.approve</c>.</summary>
    Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken);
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
public sealed record SlaView(
    SlaStatus Status,
    int TargetWorkingDays,
    string StartsAt,
    DateTimeOffset? StartedAt,
    DateOnly? DueDate,
    SlaRemaining? Remaining)
{
    public static SlaView From(SlaResult sla) =>
        new(sla.Status, sla.TargetWorkingDays, "approval", sla.StartedAt, sla.DueDate, sla.Remaining);
}

/// <param name="ActualAt">When it was reached; null until then.</param>
/// <param name="ExpectedOn">An expected date for a milestone not reached yet; never shown as done.</param>
public sealed record MilestoneView(string Key, MilestoneState State, DateTimeOffset? ActualAt, DateOnly? ExpectedOn);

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
    IReadOnlyList<string> VisibleTabs);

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

/// <param name="CrewMemberId">The crew member, as the access log's subject; not sent.</param>
public sealed record RequestOverviewView(
    CreationDetailsView Creation,
    InitiationSummaryView Initiation,
    IReadOnlyList<OverviewTimelineItem> Timeline,
    InformationAtCreationView InformationAtCreation,
    IReadOnlyList<InitialDocumentView> InitialDocuments,
    NextActionView NextAction,
    [property: JsonIgnore] int CrewMemberId);

/// <summary>The detail page's queries. Pure reads: the API writes the access log (decision 7).</summary>
public interface IRequestDetails
{
    /// <summary>The page frame, a draft reference, or null when the viewer can't open the request (404).</summary>
    Task<RequestDetailOutcome?> GetAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The Overview tab; null when the viewer can't open the request or it is a draft (404).</summary>
    Task<RequestOverviewView?> GetOverviewAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// An initial document's file (decision 5): an attachment included in a submitted request the viewer can open.
    /// Null otherwise (404). A draft's files are served by Step 4's endpoint.
    /// </summary>
    Task<AttachmentContent?> GetDocumentAsync(int requestId, int attachmentId, CancellationToken cancellationToken);
}

public sealed class RequestDetailService(
    IRequestDetailStore store,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    IFileStorage storage,
    TimeProvider clock) : IRequestDetails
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
        var detail = RequestDetailBuilder.Detail(data, viewer, calendar, clock.GetUtcNow());
        return new RequestDetailOutcome(detail, null, data.Crew.Id);
    }

    public async Task<RequestOverviewView?> GetOverviewAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId, cancellationToken) is not var (data, viewer) || data.Stage == MedicalRequestStage.Draft)
        {
            return null;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var documents = await store.IncludedAttachmentsAsync(data.Id, cancellationToken);
        var actorIds = data.History.Where(h => h.ChangedBy is not null).Select(h => h.ChangedBy!.Value).Distinct().ToList();
        var names = actorIds.Count == 0 ? new Dictionary<int, string>() : await store.UserNamesAsync(actorIds, cancellationToken);
        var approverRoles = ApproverRoleNames(await store.ApproverRolesAsync(cancellationToken));
        return RequestDetailBuilder.Overview(data, viewer, calendar, clock.GetUtcNow(), documents, names, approverRoles);
    }

    public async Task<AttachmentContent?> GetDocumentAsync(int requestId, int attachmentId, CancellationToken cancellationToken)
    {
        if (await FindAsync(requestId, cancellationToken) is not var (data, _) || data.Stage == MedicalRequestStage.Draft)
        {
            return null;
        }

        if (await store.IncludedAttachmentAsync(data.Id, attachmentId, cancellationToken) is not { } file)
        {
            return null;
        }

        var key = file.StorageKey;
        return new AttachmentContent(
            data.Id, file.Id, data.Crew.Id, file.FileName, file.ContentType, file.SizeBytes,
            token => storage.OpenReadAsync(key, token));
    }

    private async Task<(RequestDetailData Data, RequestViewerContext Viewer)?> FindAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return null;
        }

        var canApprove = permissions.Has(Permissions.MedicalRequestsApprove);
        var data = await store.FindAsync(requestId, userId, canApprove, cancellationToken);
        if (data is null)
        {
            return null;
        }

        var viewer = new RequestViewerContext(
            IsCreator: data.CreatedBy == userId,
            IsSubmitter: data.SubmittedBy == userId,
            CanCreate: permissions.Has(Permissions.MedicalRequestsCreate),
            CanApprove: canApprove,
            CanViewAudit: permissions.Has(Permissions.AuditView));
        return (data, viewer);
    }

    /// <summary>Administrator holds every permission by definition, so it doesn't name who approves.</summary>
    private static IReadOnlyList<string> ApproverRoleNames(IReadOnlyList<ApproverRole> roles) =>
        roles.Where(r => !string.Equals(r.Code, SystemRoles.Administrator, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Name)
            .Order(StringComparer.Ordinal)
            .ToList();
}

/// <summary>Turns the store's facts into the views. Pure, so it is tested without a database or a clock.</summary>
public static class RequestDetailBuilder
{
    public static RequestDetailView Detail(RequestDetailData data, RequestViewerContext viewer, WorkingCalendar calendar, DateTimeOffset now)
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
            RequestActionPolicy.Allowed(data.Stage, viewer),
            RequestDetailTabs.Visible(viewer));
    }

    public static RequestOverviewView Overview(
        RequestDetailData data,
        RequestViewerContext viewer,
        WorkingCalendar calendar,
        DateTimeOffset now,
        IReadOnlyList<InitialDocumentView> documents,
        IReadOnlyDictionary<int, string> userNames,
        IReadOnlyList<string> approverRoles)
    {
        var sla = Sla(data, calendar, now);
        var creation = new CreationDetailsView(
            data.SubmissionNumber ?? data.DraftNumber,
            data.RequestedAt,
            data.RequestingUnit,
            new RequestTypeView(data.RequestType, data.RequestTypeOtherText),
            data.Purpose.Name,
            data.Deployment?.VesselName,
            data.Priority,
            data.CoverageType is { } type ? new CoverageView(type, data.CompanySharePercent) : null);

        var initiation = new InitiationSummaryView(
            InitiationSummary.Callout(data.Stage, data.Purpose.Name, approverRoles),
            InitiationSummary.Checklist(SubmissionReadinessSnapshot.FromJson(data.ReadinessSnapshot), data.Stage, data.History));

        var information = new InformationAtCreationView(
            data.Purpose.Name,
            Target(data, calendar),
            sla.TargetWorkingDays,
            "approval",
            sla.Status,
            EstimatedCompletion(data, sla, calendar));

        return new RequestOverviewView(
            creation,
            initiation,
            Timeline(data, userNames),
            information,
            documents,
            NextActionResolver.Resolve(data.Stage, viewer, approverRoles, data.AppointmentDate, data.ClinicName),
            data.Crew.Id);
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

    public static SlaResult Sla(RequestDetailData data, WorkingCalendar calendar, DateTimeOffset now)
    {
        var approvedAt = data.History.Where(h => h.ToStatus == MedicalRequestStage.Approved).Select(h => (DateTimeOffset?)h.ChangedAt).Min();
        var facts = new SlaFacts(
            data.Stage,
            approvedAt,
            data.RequestedAt,
            data.CompletedAt,
            data.PurposeSlaTargetWorkingDays ?? SlaCalculator.DefaultTargetWorkingDays);
        return SlaCalculator.Calculate(facts, calendar, now);
    }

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

    private static TargetCompletionView Target(RequestDetailData data, WorkingCalendar calendar)
    {
        var from = data.RequestedAt is { } requested ? calendar.DateOf(requested) : data.TargetCompletionDate;
        return new TargetCompletionView(data.TargetCompletionDate, calendar.WorkingDaysBetween(from, data.TargetCompletionDate));
    }

    private static CrewSummaryView Crew(RequestDetailData data)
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
