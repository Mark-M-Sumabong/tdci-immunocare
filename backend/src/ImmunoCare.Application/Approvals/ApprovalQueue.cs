using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;

namespace ImmunoCare.Application.Approvals;

// The approvals queue (decision 4) and the Process Tracking sub-event rows (X-8). Pure where they can be.

/// <summary>What the queue shows about a change request besides the change itself.</summary>
/// <param name="CrewId">For the access log.</param>
/// <param name="ReasonName">The reason's name, even if it was deactivated since; its code when it is gone.</param>
public sealed record ApprovalQueueSubject(string RequestNumber, int CrewId, string CrewName, string? SubmittedByName, string? ReasonName);

/// <summary>One pending approval, read across the client's requests.</summary>
public sealed record ApprovalQueueFact(ApprovalInstance Instance, ChangeRequest ChangeRequest, ApprovalQueueSubject Subject);

/// <summary>One open escalation and who has it now (X-12).</summary>
public sealed record EscalationQueueFact(ChangeRequest ChangeRequest, EscalationAssignment Assignment, ApprovalQueueSubject Subject);

/// <summary>What is asked of the user: an approval step's kind, or the next answer to an escalation.</summary>
public enum ApprovalAsk
{
    Approve,

    /// <summary>The clinic's answer to a cancellation, or an escalation nobody has acknowledged yet.</summary>
    Acknowledge,

    /// <summary>An escalation that was acknowledged.</summary>
    Resolve,
}

/// <summary>
/// An approval step or an escalation waiting for the user: never the reason's text, nothing clinical, no amounts (decision 4).
/// </summary>
/// <param name="InstanceId">The approval; null for an escalation, which has none.</param>
public sealed record ApprovalQueueItem(
    int? InstanceId,
    uint? InstanceVersion,
    int Level,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalAsk>))] ApprovalAsk Ask,
    int ChangeRequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestKind>))] ChangeRequestKind Kind,
    int RequestId,
    string RequestNumber,
    [property: JsonIgnore] int CrewId,
    string CrewName,
    string? ReasonCode,
    string? ReasonName,
    int? SubmittedBy,
    string? SubmittedByName,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset DueAt,
    bool Overdue)
{
    /// <summary>The step's allowance, for the new queue's bar (Part 3); null for an escalation. Not sent by <c>approvals/mine</c>.</summary>
    [JsonIgnore]
    public int? DueWorkingHours { get; init; }
}

/// <summary>One of the user's own decisions, for <c>status=decided</c>.</summary>
public sealed record ApprovalDecidedItem(
    int InstanceId,
    int Level,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalDecisionKind>))] ApprovalDecisionKind Decision,
    int ChangeRequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestKind>))] ChangeRequestKind Kind,
    int RequestId,
    string RequestNumber,
    [property: JsonIgnore] int CrewId,
    string CrewName,
    DateTimeOffset DecidedAt);

public static class ApprovalQueue
{
    public const int DecidedLimit = 50;

    /// <summary>The steps active now that <paramref name="approver"/> may decide and the escalations they have, the earliest due first.</summary>
    public static IReadOnlyList<ApprovalQueueItem> Pending(
        Approver approver, IEnumerable<ApprovalQueueFact> facts, IEnumerable<EscalationQueueFact> escalations, WorkingCalendar calendar, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(approver);
        ArgumentNullException.ThrowIfNull(calendar);
        var steps = facts
            .Where(f => f.Instance.Current is { } step
                && f.ChangeRequest.Status == ChangeRequestStatus.PendingApproval
                && f.ChangeRequest.Requester != approver.UserId
                && ApprovalEngine.Fits(step, approver))
            .Select(f =>
            {
                var step = f.Instance.Current!;
                var due = ApprovalEngine.DueAt(f.Instance, calendar)!.Value;
                var ask = step.Kind == ApprovalStepKind.Acknowledge ? ApprovalAsk.Acknowledge : ApprovalAsk.Approve;
                return Item(f.ChangeRequest, f.Subject, step.Level, ask, due, now > due) with
                {
                    InstanceId = f.Instance.Id,
                    InstanceVersion = f.Instance.Version,
                    DueWorkingHours = step.DueWorkingHours,
                };
            });
        var raised = escalations
            .Where(f => f.ChangeRequest is { IsEscalation: true, IsOpen: true }
                && f.Assignment.IsRecipient(approver, f.ChangeRequest.Requester))
            .Select(f => Item(
                f.ChangeRequest,
                f.Subject,
                f.Assignment.Level,
                f.ChangeRequest.Status == ChangeRequestStatus.InReview ? ApprovalAsk.Resolve : ApprovalAsk.Acknowledge,
                f.Assignment.DueAt,
                EscalationRules.IsOverdue(f.ChangeRequest.Status, f.Assignment.DueAt, now)));
        return steps.Concat(raised)
            .OrderBy(i => i.DueAt)
            .ThenBy(i => i.ChangeRequestId)
            .ToList();
    }

    private static ApprovalQueueItem Item(ChangeRequest change, ApprovalQueueSubject subject, int level, ApprovalAsk ask, DateTimeOffset due, bool overdue) => new(
        null,
        null,
        level,
        ask,
        change.Id,
        change.Kind,
        change.MedicalRequestId,
        subject.RequestNumber,
        subject.CrewId,
        subject.CrewName,
        change.ReasonCode,
        subject.ReasonName,
        change.SubmittedBy,
        subject.SubmittedByName,
        change.SubmittedAt,
        due,
        overdue);
}

/// <summary>The queue's reads (Infrastructure, Module A2), for the session's client.</summary>
public interface IApprovalQueueStore
{
    /// <summary>
    /// The pending instances that name this person (by role or by name), with their change request and the request's
    /// number and crew name. <see cref="ApprovalQueue.Pending"/> then keeps the ones whose active step is theirs.
    /// </summary>
    Task<IReadOnlyList<ApprovalQueueFact>> PendingAsync(Approver approver, CancellationToken cancellationToken);

    /// <summary>
    /// The open escalations that were ever raised to this person. <see cref="ApprovalQueue.Pending"/> then keeps the ones
    /// they have now.
    /// </summary>
    Task<IReadOnlyList<EscalationQueueFact>> EscalationsAsync(Approver approver, CancellationToken cancellationToken);

    Task<IReadOnlyList<ApprovalDecidedItem>> DecidedByAsync(int userId, int limit, CancellationToken cancellationToken);

    Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken);

    /// <summary>The client's working calendar (its time zone and holidays).</summary>
    Task<WorkingCalendar> CalendarAsync(CancellationToken cancellationToken);
}

public sealed record ApprovalQueuePage(IReadOnlyList<ApprovalQueueItem> Pending, IReadOnlyList<ApprovalDecidedItem> Decided);

public interface IApprovalQueueQueries
{
    /// <summary><c>GET approvals/mine</c>: <paramref name="status"/> is <c>pending</c> (default) or <c>decided</c>; null without a user.</summary>
    Task<ApprovalQueuePage?> MineAsync(string? status, CancellationToken cancellationToken);
}

public sealed class ApprovalQueueService(
    IApprovalQueueStore store, ICurrentClient currentClient, ICurrentUser currentUser, ICurrentPermissions permissions, TimeProvider clock) : IApprovalQueueQueries
{
    public const string Pending = "pending";
    public const string Decided = "decided";

    public async Task<ApprovalQueuePage?> MineAsync(string? status, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is null || currentUser.UserId is not { } userId)
        {
            return null;
        }

        if (string.Equals(status, Decided, StringComparison.Ordinal))
        {
            return new ApprovalQueuePage([], await store.DecidedByAsync(userId, ApprovalQueue.DecidedLimit, cancellationToken));
        }

        var approver = new Approver(userId, await store.RoleCodesAsync(userId, cancellationToken));
        var calendar = await store.CalendarAsync(cancellationToken);
        var steps = await store.PendingAsync(approver, cancellationToken);

        // Acting on an escalation needs its permission too, so without it none waits for the user.
        var escalations = permissions.Has(Permissions.MedicalRequestsResolveEscalation) ? await store.EscalationsAsync(approver, cancellationToken) : [];
        return new ApprovalQueuePage(ApprovalQueue.Pending(approver, steps, escalations, calendar, clock.GetUtcNow()), []);
    }
}

/// <summary>What a sub-event row is built from: one submitted change request.</summary>
/// <param name="ParentKey">The process step that was active when it was submitted; null after the last step.</param>
public sealed record ChangeRequestFact(
    int Id,
    ChangeRequestKind Kind,
    ChangeRequestStatus Status,
    string? ParentKey,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? FinishedAt,
    string? RequesterName,
    int? EscalationLevel);

/// <summary>
/// The Process Tracking <c>subEvent</c> rows (process-tracking D6, actions X-8): one per submitted change request, e.g.
/// "Reschedule Request (In Process)". Drafts aren't shown. Texts are keys: <c>subEvents.{kind}</c> and
/// <c>subEvents.status.{status}</c>.
/// </summary>
public static class ChangeRequestSubEvents
{
    public const string Kind = "subEvent";

    public static IReadOnlyList<ProcessTrackingRowView> Rows(IEnumerable<ChangeRequestFact> facts) =>
        facts
            .Where(f => f.Status != ChangeRequestStatus.Draft)
            .OrderBy(f => f.SubmittedAt)
            .ThenBy(f => f.Id)
            .Select(f => new ProcessTrackingRowView(
                Kind,
                $"change-request-{f.Id}",
                Number: 0,
                Name: $"subEvents.{KindKey(f.Kind)}",
                Status: StepStatus(f.Status),
                Owner: new ProcessOwnerView(OwnerKinds.Person, f.RequesterName, null),
                At: f.FinishedAt ?? f.SubmittedAt,
                Remark: new ProcessRemarkView(
                    $"subEvents.status.{StatusKey(f.Status)}",
                    f.EscalationLevel is { } level
                        ? new Dictionary<string, string> { ["level"] = level.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                        : null))
            {
                ParentKey = f.ParentKey,
            })
            .ToList();

    /// <summary>Waiting → In Progress; applied or resolved → Completed; rejected, withdrawn or closed → Cancelled.</summary>
    public static ProcessStepStatus StepStatus(ChangeRequestStatus status) => status switch
    {
        ChangeRequestStatus.Applied or ChangeRequestStatus.Resolved => ProcessStepStatus.Completed,
        ChangeRequestStatus.Rejected or ChangeRequestStatus.Withdrawn or ChangeRequestStatus.Closed => ProcessStepStatus.Cancelled,
        _ => ProcessStepStatus.InProgress,
    };

    /// <summary>
    /// The step in progress at <paramref name="stage"/>, which a change request submitted then sits under: the next
    /// milestone not reached. Null once the request is closed (the row then follows the last step).
    /// </summary>
    public static string? ParentKeyFor(Domain.Medical.MedicalRequestStage stage) => stage switch
    {
        Domain.Medical.MedicalRequestStage.PendingApproval => RequestMilestones.Approved,
        Domain.Medical.MedicalRequestStage.Approved => RequestMilestones.ClinicScheduled,
        Domain.Medical.MedicalRequestStage.Scheduled => RequestMilestones.MedicalExamination,
        Domain.Medical.MedicalRequestStage.InProgress => RequestMilestones.ResultsClearance,
        Domain.Medical.MedicalRequestStage.ForReview => RequestMilestones.FitToWork,
        _ => null,
    };

    /// <summary>The kind's key: <c>edit</c>, <c>reschedule</c>, <c>escalation</c>, <c>cancellation</c>, <c>reopen</c>.</summary>
    public static string KindKey(ChangeRequestKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>In Process while waiting (pending approval, open, in review); otherwise the outcome.</summary>
    public static string StatusKey(ChangeRequestStatus status) => status switch
    {
        ChangeRequestStatus.PendingApproval or ChangeRequestStatus.Open or ChangeRequestStatus.InReview => "in-process",
        ChangeRequestStatus.Applied => "applied",
        ChangeRequestStatus.Rejected => "rejected",
        ChangeRequestStatus.Withdrawn => "withdrawn",
        ChangeRequestStatus.Resolved => "resolved",
        ChangeRequestStatus.Closed => "closed",
        _ => "draft",
    };
}
