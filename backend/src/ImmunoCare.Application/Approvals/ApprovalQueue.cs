using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;

namespace ImmunoCare.Application.Approvals;

// The approvals queue (decision 4) and the Process Tracking sub-event rows (X-8). Pure where they can be.

/// <summary>One pending approval with what the queue shows about it, read across the client's requests.</summary>
public sealed record ApprovalQueueFact(ApprovalInstance Instance, ChangeRequest ChangeRequest, string RequestNumber, string CrewName, string? SubmittedByName);

/// <summary>
/// A step waiting for the user: never the reason's text, nothing clinical, no amounts (decision 4).
/// </summary>
public sealed record ApprovalQueueItem(
    int InstanceId,
    uint InstanceVersion,
    int Level,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalStepKind>))] ApprovalStepKind StepKind,
    int ChangeRequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestKind>))] ChangeRequestKind Kind,
    int RequestId,
    string RequestNumber,
    string CrewName,
    string? ReasonCode,
    int? SubmittedBy,
    string? SubmittedByName,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset DueAt,
    bool Overdue);

/// <summary>One of the user's own decisions, for <c>status=decided</c>.</summary>
public sealed record ApprovalDecidedItem(
    int InstanceId,
    int Level,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalDecisionKind>))] ApprovalDecisionKind Decision,
    int ChangeRequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestKind>))] ChangeRequestKind Kind,
    int RequestId,
    string RequestNumber,
    DateTimeOffset DecidedAt);

public static class ApprovalQueue
{
    public const int DecidedLimit = 50;

    /// <summary>The steps active now that <paramref name="approver"/> may decide, most urgent first.</summary>
    public static IReadOnlyList<ApprovalQueueItem> Pending(Approver approver, IEnumerable<ApprovalQueueFact> facts, WorkingCalendar calendar, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(approver);
        ArgumentNullException.ThrowIfNull(calendar);
        return facts
            .Where(f => f.Instance.Current is { } step
                && f.ChangeRequest.Status == ChangeRequestStatus.PendingApproval
                && f.ChangeRequest.Requester != approver.UserId
                && ApprovalEngine.Fits(step, approver))
            .Select(f =>
            {
                var step = f.Instance.Current!;
                var due = ApprovalEngine.DueAt(f.Instance, calendar)!.Value;
                return new ApprovalQueueItem(
                    f.Instance.Id,
                    f.Instance.Version,
                    step.Level,
                    step.Kind,
                    f.ChangeRequest.Id,
                    f.ChangeRequest.Kind,
                    f.ChangeRequest.MedicalRequestId,
                    f.RequestNumber,
                    f.CrewName,
                    f.ChangeRequest.ReasonCode,
                    f.ChangeRequest.SubmittedBy,
                    f.SubmittedByName,
                    f.ChangeRequest.SubmittedAt,
                    due,
                    now > due);
            })
            .OrderBy(i => i.DueAt)
            .ThenBy(i => i.InstanceId)
            .ToList();
    }
}

/// <summary>The queue's reads (Infrastructure, Module A2), for the session's client.</summary>
public interface IApprovalQueueStore
{
    /// <summary>
    /// The pending instances that name this person (by role or by name), with their change request and the request's
    /// number and crew name. <see cref="ApprovalQueue.Pending"/> then keeps the ones whose active step is theirs.
    /// </summary>
    Task<IReadOnlyList<ApprovalQueueFact>> PendingAsync(Approver approver, CancellationToken cancellationToken);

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

public sealed class ApprovalQueueService(IApprovalQueueStore store, ICurrentClient currentClient, ICurrentUser currentUser, TimeProvider clock) : IApprovalQueueQueries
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
        var pending = ApprovalQueue.Pending(approver, await store.PendingAsync(approver, cancellationToken), calendar, clock.GetUtcNow());
        return new ApprovalQueuePage(pending, []);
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
