using System.Text.Json.Serialization;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;

namespace ImmunoCare.Application.Approvals;

// Reading change requests (medical-request-actions.md, Part 2, section 11): a request's list, one change request with
// its approval progress, and the reason lists. Drafts are their creator's only.

/// <summary>A row of a request's change requests. Never the reason's text: that is on the change request itself.</summary>
/// <param name="CurrentLevel">The approval step waiting, or the open escalation's level; null once finished.</param>
public sealed record ChangeRequestSummaryView(
    int Id,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestKind>))] ChangeRequestKind Kind,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestStatus>))] ChangeRequestStatus Status,
    string? ReasonCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SubmittedAt,
    string? SubmittedByName,
    DateTimeOffset? FinishedAt,
    int? CurrentLevel,
    uint Version);

public sealed record ChangeRequestListView(IReadOnlyList<ChangeRequestSummaryView> Items);

/// <summary>One step of an approval, as the change request shows it (decision 1).</summary>
/// <param name="ApproverLabel">The role's name, or the named user's.</param>
/// <param name="CanDecide">The viewer may decide it now.</param>
public sealed record ApprovalStepView(
    int Level,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalStepKind>))] ApprovalStepKind Kind,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApproverKind>))] ApproverKind ApproverKind,
    string? RoleCode,
    string ApproverLabel,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalStepStatus>))] ApprovalStepStatus Status,
    bool Overdue,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? DueAt,
    DateTimeOffset? DecidedAt,
    string? DecidedByName,
    string? ReasonCode,
    string? Note,
    [property: JsonConverter(typeof(JsonStringEnumConverter<AcknowledgementSource>))] AcknowledgementSource? Source,
    bool CanDecide);

public sealed record ApprovalProgressView(int InstanceId, uint Version, [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalInstanceStatus>))] ApprovalInstanceStatus Status, int CurrentLevel, IReadOnlyList<ApprovalStepView> Steps);

public sealed record ChangeRequestFileView(int AttachmentId, string FileName, string ContentType, long SizeBytes, DateTimeOffset UploadedAt);

/// <summary>A change request in full: what it asks, why, what it replaced, and where its approval stands.</summary>
/// <param name="Changes">The fields it changes, before and after, with names (Edit).</param>
/// <param name="AllowedActions">
/// What the viewer may do: <c>update</c> and <c>submit</c> (their draft), <c>withdraw</c>, and <c>approve</c>,
/// <c>reject</c> or <c>acknowledge</c> (their step). An escalation's recipient: <c>acknowledge</c>, <c>add-note</c>,
/// <c>resolve</c> and <c>escalate-further</c>.
/// </param>
/// <param name="Escalation">Only for a submitted escalation.</param>
/// <param name="Impact">Only for a cancellation that waits or was applied: its impact analysis, for its approvers.</param>
public sealed record ChangeRequestView(
    int Id,
    int RequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestKind>))] ChangeRequestKind Kind,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestStatus>))] ChangeRequestStatus Status,
    int PayloadVersion,
    JsonElement Payload,
    JsonElement? Before,
    IReadOnlyList<ChangeRequestFieldView> Changes,
    string? ReasonCode,
    string? ReasonText,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    DateTimeOffset? SubmittedAt,
    string? SubmittedByName,
    DateTimeOffset? FinishedAt,
    string? FinishedByName,
    uint Version,
    ApprovalProgressView? Approval,
    IReadOnlyList<ChangeRequestFileView> Attachments,
    IReadOnlyList<string> AllowedActions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EscalationView? Escalation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ImpactCheckView>? Impact = null);

public sealed record ChangeReasonView(string Code, string Name, bool RequiresNote);

public sealed record ChangeReasonsView(IReadOnlyList<ChangeReasonView> Items);

public static class ChangeRequestActions
{
    public const string Update = "update";
    public const string Submit = "submit";
    public const string Withdraw = "withdraw";
    public const string Approve = "approve";
    public const string Reject = "reject";
    public const string Acknowledge = "acknowledge";
    public const string AddNote = "add-note";
    public const string Resolve = "resolve";
    public const string EscalateFurther = "escalate-further";
}

/// <summary>The reads (Infrastructure, Module A2), for the session's client.</summary>
public interface IChangeRequestReadStore
{
    /// <summary>
    /// The request when <paramref name="userId"/> may open it: decision 8 of the detail doc, plus a user named on a step
    /// of one of its approvals, or told of one of its escalations (X-7). Null otherwise.
    /// </summary>
    Task<ChangeRequestTarget?> RequestAsync(int requestId, int userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ChangeRequest>> ForRequestAsync(int requestId, CancellationToken cancellationToken);

    Task<ChangeRequest?> ChangeRequestAsync(int changeRequestId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ApprovalInstance>> InstancesAsync(IReadOnlyCollection<int> instanceIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<ApprovalStepDecision>> DecisionsAsync(int instanceId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ChangeRequestFileView>> AttachmentsAsync(int changeRequestId, CancellationToken cancellationToken);

    Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken);

    /// <summary>The client's role names by code.</summary>
    Task<IReadOnlyDictionary<string, string>> RoleNamesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken);

    /// <summary>The active users of the client who fit a step.</summary>
    Task<IReadOnlyList<int>> ApproverUserIdsAsync(ApprovalStepSpec step, CancellationToken cancellationToken);

    /// <summary>The client's active escalation levels.</summary>
    Task<IReadOnlyList<EscalationLevel>> EscalationLevelsAsync(CancellationToken cancellationToken);

    /// <summary>What happened to an escalation, oldest first.</summary>
    Task<IReadOnlyList<EscalationEvent>> EscalationEventsAsync(int changeRequestId, CancellationToken cancellationToken);

    /// <summary>When each user was last told that an escalation was raised to them.</summary>
    Task<IReadOnlyDictionary<int, DateTimeOffset>> EscalationNoticesAsync(int changeRequestId, CancellationToken cancellationToken);

    /// <summary>The active reasons of a list, in order.</summary>
    Task<IReadOnlyList<ChangeReason>> ReasonsAsync(ChangeReasonSet set, CancellationToken cancellationToken);

    /// <summary>The client's active reschedule reasons, in their order.</summary>
    Task<IReadOnlyList<RescheduleReasonView>> RescheduleReasonsAsync(CancellationToken cancellationToken);

    /// <summary>The client's active cancel reasons, in their order.</summary>
    Task<IReadOnlyList<CancelReasonView>> CancelReasonsAsync(CancellationToken cancellationToken);
}

public interface IChangeRequestQueries
{
    /// <summary>The request's change requests, newest first; null when the user can't open the request.</summary>
    Task<ChangeRequestListView?> ListAsync(int requestId, string? kind, string? status, CancellationToken cancellationToken);

    /// <summary>One change request; null when it can't be seen (another client's, someone else's draft, or its request can't be opened).</summary>
    Task<ChangeRequestView?> GetAsync(int changeRequestId, CancellationToken cancellationToken);

    /// <summary><c>set</c> is <c>edit</c>, <c>reschedule</c>, <c>escalation</c>, <c>cancellation</c>, <c>reopen</c> or <c>rejection</c>; null for an unknown list.</summary>
    Task<ChangeReasonsView?> ReasonsAsync(string? set, CancellationToken cancellationToken);
}

public sealed class ChangeRequestQueryService(
    IEnumerable<IChangeRequestKindHandler> handlers,
    IChangeRequestReadStore store,
    EscalationImpact impact,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IChangeRequestQueries
{
    /// <summary>The reschedule reasons' name in <c>change-reasons/{set}</c>.</summary>
    public const string RescheduleSet = "reschedule";

    /// <summary>The cancel reasons' name in <c>change-reasons/{set}</c>.</summary>
    public const string CancellationSet = "cancellation";

    public async Task<ChangeRequestListView?> ListAsync(int requestId, string? kind, string? status, CancellationToken cancellationToken)
    {
        if (UserId() is not { } userId || await store.RequestAsync(requestId, userId, cancellationToken) is null)
        {
            return null;
        }

        ChangeRequestKind? kindFilter = Enum.TryParse<ChangeRequestKind>(kind, ignoreCase: false, out var k) ? k : null;
        ChangeRequestStatus? statusFilter = Enum.TryParse<ChangeRequestStatus>(status, ignoreCase: false, out var s) ? s : null;
        var rows = (await store.ForRequestAsync(requestId, cancellationToken))
            .Where(c => Visible(c, userId)
                && (kind is null || c.Kind == kindFilter)
                && (status is null || c.Status == statusFilter))
            .OrderByDescending(c => c.SubmittedAt ?? c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .ToList();
        var instances = (await store.InstancesAsync([.. rows.Select(r => r.ApprovalInstanceId).OfType<int>()], cancellationToken))
            .ToDictionary(i => i.Id);
        var names = await store.UserNamesAsync([.. rows.Select(r => r.SubmittedBy).OfType<int>().Distinct()], cancellationToken);
        return new ChangeRequestListView([.. rows.Select(c => new ChangeRequestSummaryView(
            c.Id,
            c.Kind,
            c.Status,
            c.ReasonCode,
            c.CreatedAt,
            c.SubmittedAt,
            c.SubmittedBy is { } by ? names.GetValueOrDefault(by) : null,
            c.FinishedAt,
            c is { IsEscalation: true, IsOpen: true } ? c.EscalationLevel
                : c.ApprovalInstanceId is { } id && instances.TryGetValue(id, out var instance) && instance.IsPending ? instance.CurrentLevel : null,
            c.Version))]);
    }

    public async Task<ChangeRequestView?> GetAsync(int changeRequestId, CancellationToken cancellationToken)
    {
        if (UserId() is not { } userId
            || await store.ChangeRequestAsync(changeRequestId, cancellationToken) is not { } changeRequest
            || !Visible(changeRequest, userId)
            || await store.RequestAsync(changeRequest.MedicalRequestId, userId, cancellationToken) is null)
        {
            return null;
        }

        var instance = changeRequest.ApprovalInstanceId is { } instanceId
            ? (await store.InstancesAsync([instanceId], cancellationToken)).SingleOrDefault()
            : null;
        var decisions = instance is null ? [] : await store.DecisionsAsync(instance.Id, cancellationToken);
        var approver = new Approver(userId, await store.RoleCodesAsync(userId, cancellationToken));
        var events = changeRequest is { IsEscalation: true, EscalationLevel: not null } ? await store.EscalationEventsAsync(changeRequest.Id, cancellationToken) : [];
        var named = new[] { changeRequest.CreatedBy, changeRequest.SubmittedBy, changeRequest.FinishedBy }
            .Concat(decisions.Select(d => (int?)d.DecidedBy))
            .Concat(instance?.Steps.Select(s => s.UserId) ?? [])
            .Concat(events.Select(e => (int?)e.ActedBy))
            .OfType<int>()
            .Distinct()
            .ToList();
        var names = await store.UserNamesAsync(named, cancellationToken);
        ApprovalProgressView? approval = null;
        var allowed = new List<string>();
        if (instance is not null)
        {
            var roles = await store.RoleNamesAsync(cancellationToken);
            var calendar = await calendars.GetAsync(cancellationToken);
            var states = ApprovalEngine.States(instance, decisions, calendar, clock.GetUtcNow());
            var steps = states.Select(state =>
            {
                var step = state.Step;
                var canDecide = state.Status == ApprovalStepStatus.Pending
                    && changeRequest.Status == ChangeRequestStatus.PendingApproval
                    && ApprovalEngine.Check(instance, step.Level, Expected(step), approver, changeRequest.Requester) == DecisionCheck.Allowed;
                var decided = decisions.LastOrDefault(d => d.Level == step.Level && d.Decision != ApprovalDecisionKind.Commented);
                return new ApprovalStepView(
                    step.Level,
                    step.Kind,
                    step.ApproverKind,
                    step.RoleCode,
                    Label(step, roles, names),
                    state.Status,
                    state.Overdue,
                    state.ActivatedAt,
                    state.DueAt,
                    state.DecidedAt,
                    state.DecidedBy is { } by ? names.GetValueOrDefault(by) : null,
                    decided?.Decision == ApprovalDecisionKind.Rejected ? decided.ReasonCode : null,
                    decided?.Note,
                    decided?.Source,
                    canDecide);
            }).ToList();
            approval = new ApprovalProgressView(instance.Id, instance.Version, instance.Status, instance.CurrentLevel, steps);
            if (steps.FirstOrDefault(s => s.CanDecide) is { } mine)
            {
                allowed.AddRange(mine.Kind == ApprovalStepKind.Acknowledge
                    ? [ChangeRequestActions.Acknowledge, ChangeRequestActions.Reject]
                    : [ChangeRequestActions.Approve, ChangeRequestActions.Reject]);
            }
        }

        var escalation = EscalationAssignment.Current(events) is { } assignment
            ? await EscalationAsync(changeRequest, assignment, events, approver, names, allowed, cancellationToken)
            : null;
        var own = changeRequest.Requester == userId;
        if (changeRequest.Status == ChangeRequestStatus.Draft && own)
        {
            allowed.InsertRange(0, [ChangeRequestActions.Update, ChangeRequestActions.Submit]);
        }

        if (changeRequest.CanMoveTo(ChangeRequestStatus.Withdrawn)
            && (own || (changeRequest.Status != ChangeRequestStatus.Draft && permissions.Has(Permissions.MedicalRequestsWithdrawChangeRequest))))
        {
            allowed.Add(ChangeRequestActions.Withdraw);
        }

        var handler = handlers.FirstOrDefault(h => h.Kind == changeRequest.Kind);
        return new ChangeRequestView(
            changeRequest.Id,
            changeRequest.MedicalRequestId,
            changeRequest.Kind,
            changeRequest.Status,
            changeRequest.PayloadVersion,
            Parse(changeRequest.Payload)!.Value,
            Parse(changeRequest.Before),
            handler is null ? [] : await handler.DescribeAsync(changeRequest, cancellationToken),
            changeRequest.ReasonCode,
            changeRequest.ReasonText,
            changeRequest.CreatedAt,
            Name(changeRequest.CreatedBy, names),
            changeRequest.SubmittedAt,
            Name(changeRequest.SubmittedBy, names),
            changeRequest.FinishedAt,
            Name(changeRequest.FinishedBy, names),
            changeRequest.Version,
            approval,
            await store.AttachmentsAsync(changeRequest.Id, cancellationToken),
            allowed,
            escalation,
            handler is null ? null : await handler.ImpactAsync(changeRequest, cancellationToken));
    }

    /// <summary>The escalation's own part, adding to <paramref name="allowed"/> what its recipient may do.</summary>
    private async Task<EscalationView> EscalationAsync(
        ChangeRequest changeRequest,
        EscalationAssignment assignment,
        IReadOnlyList<EscalationEvent> events,
        Approver viewer,
        IReadOnlyDictionary<int, string> names,
        List<string> allowed,
        CancellationToken cancellationToken)
    {
        var next = changeRequest.IsOpen ? EscalationRules.Next(await store.EscalationLevelsAsync(cancellationToken), assignment.Level)?.Level : null;
        if (changeRequest.IsOpen && permissions.Has(Permissions.MedicalRequestsResolveEscalation) && assignment.IsRecipient(viewer, changeRequest.Requester))
        {
            if (changeRequest.Status == ChangeRequestStatus.Open)
            {
                allowed.Add(ChangeRequestActions.Acknowledge);
            }

            allowed.AddRange([ChangeRequestActions.AddNote, ChangeRequestActions.Resolve]);
            if (next is not null)
            {
                allowed.Add(ChangeRequestActions.EscalateFurther);
            }
        }

        var notified = await store.EscalationNoticesAsync(changeRequest.Id, cancellationToken);
        var acknowledged = events
            .Where(e => e.Kind == EscalationEventKind.Acknowledged && e.Level == assignment.Level)
            .ToDictionary(e => e.ActedBy, e => e.ActedAt);
        var parties = new EscalationParties(store);
        var cc = new List<EscalationPartyView>();
        foreach (var step in assignment.Cc)
        {
            cc.Add(await parties.ViewAsync(step, notified, null, cancellationToken));
        }

        return new EscalationView(
            assignment.Level,
            EscalationRequest.Stored(changeRequest.Payload).Priority,
            await parties.ViewAsync(assignment.Recipient, notified, acknowledged, cancellationToken, except: changeRequest.Requester),
            cc,
            assignment.AssignedAt,
            assignment.DueAt,
            EscalationRules.IsOverdue(changeRequest.Status, assignment.DueAt, clock.GetUtcNow()),
            next,
            [.. events.Select(e => new EscalationEventView(e.Kind, e.Level, e.ActedAt, Name(e.ActedBy, names), e.Text))],
            changeRequest.IsOpen ? (await impact.ReadAsync(changeRequest.MedicalRequestId, cancellationToken))?.Impact : null);
    }

    public async Task<ChangeReasonsView?> ReasonsAsync(string? set, CancellationToken cancellationToken)
    {
        // The reschedule reasons have their own table (medical-request-detail.md, S5), older than the change reasons.
        if (UserId() is not null && string.Equals(set, RescheduleSet, StringComparison.OrdinalIgnoreCase))
        {
            return new ChangeReasonsView([.. (await store.RescheduleReasonsAsync(cancellationToken))
                .Select(r => new ChangeReasonView(r.Code, r.Name, r.Code == ChangeReason.OtherCode))]);
        }

        // The cancel reasons too (medical-request-actions.md, C3).
        if (UserId() is not null && string.Equals(set, CancellationSet, StringComparison.OrdinalIgnoreCase))
        {
            return new ChangeReasonsView([.. (await store.CancelReasonsAsync(cancellationToken))
                .Select(r => new ChangeReasonView(r.Code, r.Name, r.RequiresNote))]);
        }

        if (UserId() is null || !Enum.TryParse<ChangeReasonSet>(set, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed)
            || int.TryParse(set, out _))
        {
            return null;
        }

        var reasons = await store.ReasonsAsync(parsed, cancellationToken);
        return new ChangeReasonsView([.. reasons.Select(r => new ChangeReasonView(r.Code, r.Name, r.Code == ChangeReason.OtherCode))]);
    }

    /// <summary>A draft is its creator's only; anything submitted is seen by whoever may open the request.</summary>
    private static bool Visible(ChangeRequest changeRequest, int userId) =>
        changeRequest.Status != ChangeRequestStatus.Draft || changeRequest.CreatedBy == userId;

    private static ApprovalDecisionKind Expected(ApprovalStepSpec step) =>
        step.Kind == ApprovalStepKind.Acknowledge ? ApprovalDecisionKind.Acknowledged : ApprovalDecisionKind.Approved;

    private static string Label(ApprovalStepSpec step, IReadOnlyDictionary<string, string> roles, IReadOnlyDictionary<int, string> names) => step.ApproverKind switch
    {
        ApproverKind.Role when step.RoleCode is { } code => roles.GetValueOrDefault(code, code),
        ApproverKind.User when step.UserId is { } id => names.GetValueOrDefault(id, "—"),
        _ => "—",
    };

    private static string? Name(int? userId, IReadOnlyDictionary<int, string> names) => userId is { } id ? names.GetValueOrDefault(id) : null;

    private int? UserId() => currentClient.ClientId is null ? null : currentUser.UserId;

    private static JsonElement? Parse(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
