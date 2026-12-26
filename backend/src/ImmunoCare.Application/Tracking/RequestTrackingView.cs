using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

// Step 2 of the tracking flow, View Tracking: GET /{id}/tracking (medical-request-tracking.md, section 4.2). Every part
// is what the detail page, the hub or the audit trail already answer this viewer; only the assignee and the links are read here.

// ---- What is answered ----

/// <summary>One step of the request's own process.</summary>
/// <param name="Name">Its name in the snapshot.</param>
/// <param name="At">When it was completed, or when the request ended at it; null otherwise, and when unknown.</param>
/// <param name="Since">When the step in progress began; null for the others.</param>
/// <param name="PlannedOn">For a step still to finish: the appointment for the examination, else the snapshot's target date. Null when unknown.</param>
public sealed record TrackingFlowStepView(
    string Key,
    string Name,
    ProcessStepStatus Status,
    DateTimeOffset? At,
    DateTimeOffset? Since,
    DateOnly? PlannedOn);

/// <param name="Key">The browser's text key for the one-line description. By status only, so it says nothing of the outcome.</param>
public sealed record TrackingCurrentStatusView(
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    string Key);

/// <summary>The latest activity, newest first: <paramref name="Events"/> or <paramref name="Steps"/>, never both.</summary>
/// <param name="Events">Audit rows, by the Audit Trail's own renderer; null without <c>view-audit-trail</c>.</param>
/// <param name="Steps">Without that permission: the Process Tracking rows that have happened, which everyone who opens the request sees.</param>
/// <param name="HasMore">There are older rows.</param>
public sealed record TrackingActivityView(IReadOnlyList<AuditEventView>? Events, IReadOnlyList<ProcessTrackingRowView>? Steps, bool HasMore);

/// <summary>Whether there are results. The outcome is only in the frame, with its own rule (R3).</summary>
/// <param name="Status">One of <see cref="TrackingResultStatuses"/>.</param>
public sealed record TrackingResultsView(string Status, DateTimeOffset? ReleasedAt);

public static class TrackingResultStatuses
{
    public const string Pending = "pending";
    public const string Released = "released";

    /// <summary>The request ended without results, or finished before they were recorded here.</summary>
    public const string None = "none";
}

public sealed record TrackingDocumentsView(IReadOnlyList<DocumentStatusView> Documents, TrackingResultsView Results);

public sealed record TrackingAssigneeView(int UserId, string? Name, DateTimeOffset AssignedAt);

/// <summary>An active link to a request the viewer can also open. It names no crew member.</summary>
/// <param name="Relation">One of <see cref="RequestLinkRelations"/>, from this request's side.</param>
public sealed record TrackingLinkView(
    int LinkId,
    string Relation,
    int RequestId,
    string RequestNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    string ServiceType);

/// <param name="Steps">Null when the process couldn't be read, as is <paramref name="Progress"/>; the other parts are unaffected.</param>
/// <param name="Links">Links to requests the viewer can't open are left out, without saying so.</param>
/// <param name="Issues"><see cref="RequestIssueCodes"/>, as in the hub's list.</param>
/// <param name="Shortcuts"><see cref="RelatedActions"/>: what Step 4 offers this viewer now.</param>
public sealed record RequestTrackingView(
    RequestDetailView Frame,
    SlaTurnaroundView Sla,
    IReadOnlyList<TrackingFlowStepView>? Steps,
    TrackingProgressView? Progress,
    TrackingCurrentStatusView CurrentStatus,
    NextActionView NextAction,
    TrackingActivityView Activity,
    TrackingDocumentsView Documents,
    TrackingAssigneeView? Assignee,
    IReadOnlyList<TrackingLinkView> Links,
    IReadOnlyList<string> Issues,
    IReadOnlyList<string> Shortcuts)
{
    /// <summary>The clinical documents it names by type, in id order: logged every time. Not sent.</summary>
    [JsonIgnore]
    public IReadOnlyList<int> ClinicalAttachmentIds { get; init; } = [];
}

// ---- The rules ----

/// <summary>Step 4's actions: the header's, by their own names, then the four that only tracking has.</summary>
public static class RelatedActions
{
    public const string Assign = "assign";
    public const string RemindCrew = "remind-crew";
    public const string Link = "link";
    public const string AddNote = "add-note";

    /// <summary>
    /// The same rules as the commands: Assign and Send Reminder on open requests, Link on any, each with its own
    /// permission even for someone who only reads the request; a note needs more than read access (T-3).
    /// </summary>
    public static IReadOnlyList<string> Of(MedicalRequestStage stage, IReadOnlyList<RequestAction> allowed, bool readOnly, ICurrentPermissions permissions)
    {
        var open = RequestActionPolicy.IsOpen(stage);
        var communicates = permissions.Has(Permissions.MedicalRequestsViewCommunication);
        var actions = allowed.Select(Code).ToList();
        if (open && permissions.Has(Permissions.MedicalRequestsAssign))
        {
            actions.Add(Assign);
        }

        if (open && communicates && permissions.Has(Permissions.MedicalRequestsSendCrewReminder))
        {
            actions.Add(RemindCrew);
        }

        if (permissions.Has(Permissions.MedicalRequestsLink))
        {
            actions.Add(Link);
        }

        if (!readOnly && communicates && permissions.Has(Permissions.MedicalRequestsManageNoteItems))
        {
            actions.Add(AddNote);
        }

        return actions;
    }

    /// <summary>The name <c>allowedActions</c> sends.</summary>
    private static string Code(RequestAction action) => JsonSerializer.SerializeToElement(action).GetString()!;
}

/// <summary>Turns the detail page's answers into Step 2's parts. Pure.</summary>
public static class RequestTrackingViewBuilder
{
    /// <summary>The process's steps: names and states from Process Tracking's table, planned dates from its milestones.</summary>
    /// <param name="milestones">The frame's, for the examination's appointment.</param>
    public static (IReadOnlyList<TrackingFlowStepView>? Steps, TrackingProgressView? Progress) Steps(
        ProcessTrackingView process, IReadOnlyList<MilestoneView> milestones)
    {
        if (Data<WorkflowProgressSection>(process) is not { } progress
            || Data<ProcessTrackingDetailsSection>(process) is not { } details
            || Data<KeyMilestonesSection>(process) is not { } targets)
        {
            return (null, null);
        }

        var steps = details.Rows.Where(IsStep).Select(row =>
        {
            var toFinish = row.Status is ProcessStepStatus.InProgress or ProcessStepStatus.Pending;
            return new TrackingFlowStepView(
                row.Key,
                row.Name,
                row.Status,
                row.Status is ProcessStepStatus.Completed or ProcessStepStatus.Cancelled ? row.At : null,
                row.Status == ProcessStepStatus.InProgress ? row.At : null,
                toFinish
                    ? milestones.FirstOrDefault(m => m.Key == row.Key)?.ExpectedOn ?? targets.Rows.FirstOrDefault(t => t.Key == row.Key)?.TargetDate
                    : null);
        }).ToList();
        return (steps, new TrackingProgressView(progress.Completed, progress.Total, progress.Percent));
    }

    /// <summary>What has happened, newest first: finished steps, change requests, assignments and reminders.</summary>
    public static TrackingActivityView Activity(ProcessTrackingView process, int rows)
    {
        var happened = (Data<ProcessTrackingDetailsSection>(process)?.Rows ?? [])
            .Where(r => r.At is not null && !(IsStep(r) && r.Status == ProcessStepStatus.InProgress))
            .Reverse()
            .OrderByDescending(r => r.At)
            .ToList();
        return new TrackingActivityView(null, [.. happened.Take(rows)], happened.Count > rows);
    }

    public static TrackingCurrentStatusView CurrentStatus(MedicalRequestStage stage) => new(stage, stage switch
    {
        MedicalRequestStage.PendingApproval => "pending-approval",
        MedicalRequestStage.Approved => "approved",
        MedicalRequestStage.Scheduled => "scheduled",
        MedicalRequestStage.InProgress => "in-progress",
        MedicalRequestStage.ForReview => "for-review",
        MedicalRequestStage.Completed => "completed",
        MedicalRequestStage.Rejected => "rejected",
        MedicalRequestStage.Cancelled => "cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "A draft isn't tracked."),
    });

    public static TrackingResultsView Results(MedicalRequestStage stage, ResultsData? results) =>
        results is not null ? new TrackingResultsView(TrackingResultStatuses.Released, results.ReleasedAt)
        : RequestActionPolicy.IsOpen(stage) ? new TrackingResultsView(TrackingResultStatuses.Pending, null)
        : new TrackingResultsView(TrackingResultStatuses.None, null);

    private static bool IsStep(ProcessTrackingRowView row) => row.Kind == ProcessTrackingBuilder.StepKind;

    /// <summary>Null when the section couldn't be built.</summary>
    private static T? Data<T>(ProcessTrackingView process) where T : class => process.Sections.Select(s => s.Data).OfType<T>().FirstOrDefault();
}

// ---- The service ----

/// <summary>What only tracking reads about a request the caller has already opened (Infrastructure).</summary>
public interface IRequestTrackingViewStore
{
    /// <summary>The responsible person now; null without one.</summary>
    Task<TrackingAssigneeView?> AssigneeAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The active links whose other request is in the viewer's accessible scope, oldest first.</summary>
    Task<IReadOnlyList<TrackingLinkView>> LinksAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>Everyone who was made responsible, newest first, with the notes.</summary>
    Task<IReadOnlyList<AssignmentHistoryRowView>> AssignmentsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>When the last reminder to the crew member was sent; null without one.</summary>
    Task<DateTimeOffset?> LastReminderAtAsync(int requestId, CancellationToken cancellationToken);
}

public interface IRequestTrackingViews
{
    /// <summary>Step 2's answer; null when the viewer can't open the request or it is a draft (404). A pure read: the API writes the access log.</summary>
    Task<RequestTrackingView?> GetAsync(int requestId, CancellationToken cancellationToken);
}

public sealed class RequestTrackingViewService(
    IRequestDetails details,
    IDocumentsTabStore documentsTab,
    IRequestAuditTrail auditTrail,
    IRequestTrackingStore tracking,
    IRequestTrackingViewStore store,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRequestTrackingViews
{
    /// <summary>How many rows the activity log shows; the full tab has the rest.</summary>
    public const int ActivityRows = 5;

    public async Task<RequestTrackingView?> GetAsync(int requestId, CancellationToken cancellationToken)
    {
        // Opened first: nothing below is read for a request the viewer can't open.
        if (currentUser.UserId is not { } userId || await details.GetTrackingPartsAsync(requestId, cancellationToken) is not { } parts)
        {
            return null;
        }

        var stage = parts.Data.Stage;
        if (await ActivityAsync(requestId, parts, cancellationToken) is not { } activity)
        {
            return null;
        }

        var (steps, progress) = RequestTrackingViewBuilder.Steps(parts.Process, parts.Frame.Milestones);
        var (documents, clinical) = DocumentStatusListSection.Build(await documentsTab.DocumentsAsync(requestId, cancellationToken), parts.Viewer);
        return new RequestTrackingView(
            parts.Frame,
            parts.Sla,
            steps,
            progress,
            RequestTrackingViewBuilder.CurrentStatus(stage),
            parts.NextAction,
            activity,
            new TrackingDocumentsView(documents.Documents, RequestTrackingViewBuilder.Results(stage, parts.Data.Results)),
            await store.AssigneeAsync(requestId, cancellationToken),
            await store.LinksAsync(requestId, RequestScopeViewer.From(userId, permissions), cancellationToken),
            await IssuesAsync(requestId, cancellationToken),
            RelatedActions.Of(stage, parts.Frame.AllowedActions, parts.Data.ReadOnly, permissions))
        {
            ClinicalAttachmentIds = clinical,
        };
    }

    /// <summary>
    /// The audit rows this viewer may read, without who opened the request: every visit to this page adds such a row, and
    /// they would soon be the only ones here. Null when the request was closed to the viewer meanwhile.
    /// </summary>
    private async Task<TrackingActivityView?> ActivityAsync(int requestId, RequestTrackingParts parts, CancellationToken cancellationToken)
    {
        if (!parts.Viewer.CanViewAuditTrail)
        {
            return RequestTrackingViewBuilder.Activity(parts.Process, ActivityRows);
        }

        var outcome = await auditTrail.GetEventsAsync(
            requestId, new AuditListFilter(null, null, null, null, 1, ActivityRows, WithoutAccess: true), cancellationToken);
        return outcome?.Value is { } page ? new TrackingActivityView(page.Items, null, page.Total > ActivityRows) : null;
    }

    /// <summary>The hub's own facts and rules, so the page and the list always agree.</summary>
    private async Task<IReadOnlyList<string>> IssuesAsync(int requestId, CancellationToken cancellationToken)
    {
        var facts = await tracking.FactsAsync([requestId], cancellationToken);
        return facts.Count == 0 ? [] : RequestIssueRules.Evaluate(facts[0].Issues, await calendars.GetAsync(cancellationToken), clock.GetUtcNow());
    }
}
