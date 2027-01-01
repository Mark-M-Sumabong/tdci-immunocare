using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.Communication;

// The header bell (medical-request-actions.md, Part 2, Module F1): the user's notices across every request. The
// Communication tab keeps its own list, for one request (B5).

/// <summary>
/// One notice in the bell: codes, the request's number (or the crew ID, for a crew record) and, for a message, who wrote it. Never a reason, a thread's
/// subject, a message or the crew member's name.
/// </summary>
/// <param name="ChangeKind">For the approval and escalation kinds: what kind of change it is about.</param>
/// <param name="ChangeStatus">Where that change stands now, not when the notice was written.</param>
/// <param name="AwaitsYou">For <c>ApprovalRequested</c>, <c>RecordChangeSubmitted</c> and <c>ClearanceSubmitted</c>: the step waiting now is still the user's to decide.</param>
/// <param name="RequestId">Null for a notice about a crew record.</param>
/// <param name="CrewRecord">For <c>RecordUpdateRequested</c>, left out otherwise.</param>
/// <param name="ByName">For mentions, approver notices, broadcasts, shared summaries and reports, and scheduled reviews.</param>
/// <param name="Summary">For <c>MedicalSummaryShared</c>, left out otherwise.</param>
/// <param name="RecordChange">For the record change kinds, left out otherwise.</param>
/// <param name="Clearance">For the clearance kinds, left out otherwise.</param>
/// <param name="ReviewTask">For <c>ComplianceReviewScheduled</c>, left out otherwise.</param>
/// <param name="ComplianceShareId">For <c>ComplianceReportShared</c>, left out otherwise.</param>
public sealed record InboxItemView(
    int Id,
    [property: JsonConverter(typeof(JsonStringEnumConverter<NotificationKind>))] NotificationKind Kind,
    int? RequestId,
    string? RequestNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestKind>))] ChangeRequestKind? ChangeKind,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestStatus>))] ChangeRequestStatus? ChangeStatus,
    bool AwaitsYou,
    string? ByName,
    DateTimeOffset CreatedAt,
    bool Read,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InboxCrewRecord? CrewRecord = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InboxMedicalSummary? Summary = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InboxRecordChange? RecordChange = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InboxClearance? Clearance = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InboxReviewTask? ReviewTask = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ComplianceShareId = null);

/// <param name="Status">Where the review stands now, not when the notice was written.</param>
public sealed record InboxReviewTask(
    int Id,
    DateOnly DueOn,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ReviewTaskStatus>))] ReviewTaskStatus Status);

/// <param name="EmployeeNumber">The crew ID; never the name.</param>
public sealed record InboxMedicalSummary(int Id, string Number, string EmployeeNumber);

/// <param name="EmployeeNumber">The crew ID; never the name.</param>
/// <param name="Status">Where the record update stands now, not when the notice was written.</param>
public sealed record InboxRecordChange(
    int Id,
    string Number,
    string EmployeeNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordChangeStatus>))] RecordChangeStatus Status);

/// <param name="Number">Null until it is issued.</param>
/// <param name="EmployeeNumber">The crew ID; never the name.</param>
/// <param name="Status">Where the clearance stands now, not when the notice was written.</param>
public sealed record InboxClearance(
    int Id,
    string? Number,
    string EmployeeNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DeploymentClearanceStatus>))] DeploymentClearanceStatus Status);

/// <param name="EmployeeNumber">The crew ID; never the name.</param>
/// <param name="Status">Where the update request stands now, not when the notice was written.</param>
/// <param name="UpdateRequestId">The update request.</param>
/// <param name="ForYou">False once it was given to someone else.</param>
public sealed record InboxCrewRecord(
    int CrewId,
    string EmployeeNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordUpdateStatus>))] RecordUpdateStatus Status,
    int UpdateRequestId,
    bool ForYou);

/// <param name="Unread">All of the user's unread notices, not only this page's.</param>
/// <param name="NextBefore">Pass as <c>before</c> for older notices; null on the last page.</param>
public sealed record InboxView(int Unread, IReadOnlyList<InboxItemView> Items, int? NextBefore);

/// <summary>Body of <c>POST me/notifications/inbox/read</c>: some notices, or every one up to and including an id.</summary>
public sealed record InboxReadInput(IReadOnlyList<int>? Ids, int? UpTo);

public sealed record InboxUnreadView(int Unread);

/// <summary>What the viewer may be shown, which the store turns into its filter.</summary>
/// <param name="Requests">Which requests they may open; the store completes their units.</param>
/// <param name="CanViewCommunication">Without it, notices about messages are left out (B8).</param>
/// <param name="CanViewClinical">Without it, notices about Clinical threads are left out (B3).</param>
/// <param name="CanViewCrewRecords">Without it, notices about crew records are left out.</param>
/// <param name="CanVerifyClearances">Enough for the notices that a clearance was issued or revoked.</param>
/// <param name="CanViewCompliance">Without it, notices about the Compliance Report are left out.</param>
public sealed record InboxViewer(
    Tracking.RequestScopeViewer Requests, bool CanViewCommunication, bool CanViewClinical, bool CanViewCrewRecords, bool CanVerifyClearances = false,
    bool CanViewCompliance = false)
{
    public int UserId => Requests.UserId;

    public bool CanApprove => Requests.CanApprove;
}

/// <param name="Approval">The change's approval, when it has one; also a record update's or clearance's.</param>
/// <param name="AuthorId">Of the record update or clearance: they can't decide it.</param>
/// <param name="RequestNumber">Null for a notice about a crew record.</param>
public sealed record InboxFact(
    InAppNotification Notification, string? RequestNumber, ChangeRequest? ChangeRequest, ApprovalInstance? Approval, string? ByName, InboxCrewRecord? CrewRecord = null,
    InboxMedicalSummary? Summary = null, InboxRecordChange? RecordChange = null, InboxClearance? Clearance = null, int? AuthorId = null,
    InboxReviewTask? ReviewTask = null);

/// <summary>The bell's reads and writes (Infrastructure), for the session's client.</summary>
public interface INotificationInboxStore
{
    /// <summary>The user's notices about requests they can still open, newest first, older than <paramref name="before"/>.</summary>
    Task<IReadOnlyList<InboxFact>> ReadAsync(InboxViewer viewer, int? before, int limit, CancellationToken cancellationToken);

    /// <summary>How many of the same notices are unread.</summary>
    Task<int> UnreadAsync(InboxViewer viewer, CancellationToken cancellationToken);

    /// <summary>Marks the user's own unread notices read: those in <paramref name="ids"/>, or all up to <paramref name="upTo"/>.</summary>
    Task MarkReadAsync(int userId, IReadOnlyCollection<int>? ids, int? upTo, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken);
}

public interface INotificationInbox
{
    /// <summary>Null without a user or a client.</summary>
    Task<InboxView?> ReadAsync(int? before, CancellationToken cancellationToken);

    /// <summary>
    /// Marks notices read and answers the new unread count; null without a user. An id that isn't the user's own is
    /// ignored, so the answer doesn't tell whether it exists. Personal state: not journalled.
    /// </summary>
    Task<InboxUnreadView?> MarkReadAsync(InboxReadInput input, CancellationToken cancellationToken);
}

public sealed class NotificationInboxService(
    INotificationInboxStore store,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : INotificationInbox
{
    public const int PageSize = 20;

    /// <summary>The most ids one call may mark.</summary>
    public const int MaxIds = 100;

    /// <summary>Exactly one of the two, and a list of 1 to <see cref="MaxIds"/>.</summary>
    public static bool IsValid(InboxReadInput? input) =>
        input is { Ids: { Count: > 0 and <= MaxIds }, UpTo: null } or { Ids: null, UpTo: > 0 };

    public async Task<InboxView?> ReadAsync(int? before, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer)
        {
            return null;
        }

        var facts = await store.ReadAsync(viewer, before, PageSize + 1, cancellationToken);
        var page = facts.Take(PageSize).ToList();
        var approver = page.Exists(f => Asks(f.Notification.Kind))
            ? new Approver(viewer.UserId, await store.RoleCodesAsync(viewer.UserId, cancellationToken))
            : null;
        return new InboxView(
            await store.UnreadAsync(viewer, cancellationToken),
            [.. page.Select(f => Item(f, approver))],
            facts.Count > PageSize ? page[^1].Notification.Id : null);
    }

    public async Task<InboxUnreadView?> MarkReadAsync(InboxReadInput input, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer)
        {
            return null;
        }

        await store.MarkReadAsync(viewer.UserId, input.Ids, input.UpTo, clock.GetUtcNow(), cancellationToken);
        return new InboxUnreadView(await store.UnreadAsync(viewer, cancellationToken));
    }

    private static InboxItemView Item(InboxFact fact, Approver? approver)
    {
        var notification = fact.Notification;
        return new InboxItemView(
            notification.Id,
            notification.Kind,
            notification.MedicalRequestId,
            fact.RequestNumber,
            fact.ChangeRequest?.Kind,
            fact.ChangeRequest?.Status,
            Asks(notification.Kind) && approver is not null && Awaits(fact, approver),
            notification.Kind is NotificationKind.Mention or NotificationKind.ApproverNotified or NotificationKind.Broadcast
                or NotificationKind.MedicalSummaryShared or NotificationKind.ComplianceReviewScheduled or NotificationKind.ComplianceReportShared ? fact.ByName : null,
            notification.CreatedAt,
            notification.ReadAt is not null,
            fact.CrewRecord,
            fact.Summary,
            fact.RecordChange,
            fact.Clearance,
            fact.ReviewTask,
            notification.ComplianceShareId);
    }

    /// <summary>The kinds that ask for a decision.</summary>
    private static bool Asks(NotificationKind kind) =>
        kind is NotificationKind.ApprovalRequested or NotificationKind.RecordChangeSubmitted or NotificationKind.ClearanceSubmitted;

    /// <summary>The queue's rule (decision 4): the active step fits the user, who didn't ask for the change.</summary>
    private static bool Awaits(InboxFact fact, Approver approver) =>
        fact.Approval is { IsPending: true, Current: { } step }
        && (fact.ChangeRequest is { } change ? change.Status == ChangeRequestStatus.PendingApproval && change.Requester != approver.UserId : fact.AuthorId != approver.UserId)
        && ApprovalEngine.Fits(step, approver);

    private InboxViewer? Viewer() =>
        currentClient.ClientId is null || currentUser.UserId is not { } userId
            ? null
            : new InboxViewer(
                Tracking.RequestScopeViewer.From(userId, permissions),
                permissions.Has(Permissions.MedicalRequestsViewCommunication),
                permissions.Has(Permissions.MedicalRequestsViewClinicalDocuments),
                permissions.Has(Permissions.CrewRecordsView),
                permissions.Has(Permissions.CrewRecordsVerifyClearance),
                permissions.Has(Permissions.CrewRecordsView) && permissions.Has(Permissions.CrewRecordsViewCompliance));
}
