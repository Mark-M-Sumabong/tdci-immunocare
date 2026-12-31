using System.Text.Json.Serialization;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// Change requests and their approval (medical-request-actions.md, Part 2, decisions 1, 3 and 4). Each kind's payload
// and what applying it does belong to its handler (Parts B to E); this service runs the life around them.

public sealed record CreateChangeRequestInput(string? Kind, JsonElement? Payload, string? ReasonCode, string? ReasonText, bool Submit, uint? RequestVersion);

public sealed record UpdateChangeRequestInput(uint? Version, JsonElement? Payload, string? ReasonCode, string? ReasonText);

public sealed record SubmitChangeRequestInput(uint? Version, uint? RequestVersion);

public sealed record WithdrawChangeRequestInput(uint? Version);

/// <param name="Version">The approval instance's version.</param>
/// <param name="ReasonCode">Required to reject.</param>
/// <param name="Note">Up to 500 characters; required to reject with the reason <c>other</c>.</param>
/// <param name="Source">For an acknowledgement on the clinic's behalf: Email, Phone or InPerson.</param>
public sealed record DecideStepInput(uint? Version, string? ReasonCode = null, string? Note = null, string? Source = null, int? ContactId = null);

public enum ChangeRequestOutcome
{
    Done,
    Replayed,

    /// <summary>400 with field errors.</summary>
    Invalid,

    /// <summary>404: not visible to this user.</summary>
    NotFound,

    /// <summary>404 as well, logged as <c>access.denied</c> with the missing permission.</summary>
    Refused,

    /// <summary>403 with <see cref="ChangeRequestResult{T}.Code"/> (e.g. <c>own-change-request</c>, <c>not-approver</c>).</summary>
    Forbidden,

    /// <summary>409 with <see cref="ChangeRequestResult{T}.Code"/>.</summary>
    Conflict,
}

public sealed record ChangeRequestResult<T>(
    ChangeRequestOutcome Outcome,
    T? Value = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    string? MissingPermission = null,
    int? RequestId = null)
    where T : class
{
    public static ChangeRequestResult<T> Ok(T value) => new(ChangeRequestOutcome.Done, value);

    public static ChangeRequestResult<T> Replay(T value) => new(ChangeRequestOutcome.Replayed, value);

    public static readonly ChangeRequestResult<T> NotFound = new(ChangeRequestOutcome.NotFound);

    public static ChangeRequestResult<T> RefusedFor(string permission) => new(ChangeRequestOutcome.Refused, MissingPermission: permission);

    public static ChangeRequestResult<T> Invalid(FieldErrors errors) => new(ChangeRequestOutcome.Invalid, Errors: errors.ToDictionary());

    public static ChangeRequestResult<T> Forbidden(string code) => new(ChangeRequestOutcome.Forbidden, Code: code);

    public static ChangeRequestResult<T> Conflict(string code, int? requestId = null) => new(ChangeRequestOutcome.Conflict, Code: code, RequestId: requestId);
}

/// <summary>A command's answer: the change request's state and new version.</summary>
public sealed record ChangeRequestChange(int ChangeRequestId, [property: JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestStatus>))] ChangeRequestStatus Status, uint Version, int? ApprovalInstanceId, uint? ApprovalVersion);

public static class ChangeRequestCodes
{
    public const string StaleVersion = "stale-version";
    public const string RequestClosed = "request-closed";
    public const string NotDraft = "not-draft";
    public const string NotPending = "not-pending";
    public const string DraftExists = "draft-exists";
    public const string NotYours = "not-yours";
    public const string KeyReused = "idempotency-key-reused";
    public const string ApprovalFinished = "approval-finished";
    public const string StepNotActive = "step-not-active";
    public const string NotApprover = "not-approver";
    public const string OwnChangeRequest = "own-change-request";
    public const string WrongStepKind = "wrong-step-kind";

    /// <summary>The request is open, but past the statuses this kind of change allows.</summary>
    public const string WrongStatus = "wrong-status";

    /// <summary>At the final approval: the request has moved on, and the change no longer fits it.</summary>
    public const string CannotApply = "cannot-apply";

    /// <summary>A reschedule of a request that has no appointment, or an unconfirmed one from before confirmations.</summary>
    public const string NoAppointment = "no-appointment";

    /// <summary>The time to reopen a cancelled request has passed (decision 16).</summary>
    public const string ReopenExpired = "reopen-expired";

    /// <summary>The cancelled request already has its copy.</summary>
    public const string AlreadyReopened = "already-reopened";
}

public static class ChangeRequestFields
{
    public const string Kind = "kind";
    public const string Payload = "payload";
    public const string ReasonCode = "reasonCode";
    public const string ReasonText = "reasonText";
    public const string Note = "note";
    public const string Source = "source";
    public const string Version = "version";
    public const string RequestVersion = "requestVersion";
    public const string IdempotencyKey = "idempotencyKey";
}

/// <summary>What the commands need about the request, read for update and only when the user may open it.</summary>
/// <param name="Version">The request's concurrency token.</param>
/// <param name="CreatedBy">Who created the request.</param>
public sealed record ChangeRequestTarget(int RequestId, int ClientId, MedicalRequestStage Stage, uint Version, int? CreatedBy)
{
    public bool Closed => Stage is MedicalRequestStage.Completed or MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled;

    /// <summary>Approved or later, and not rejected or cancelled.</summary>
    public bool Approved => Stage is MedicalRequestStage.Approved or MedicalRequestStage.Scheduled or MedicalRequestStage.InProgress
        or MedicalRequestStage.ForReview or MedicalRequestStage.Completed;
}

/// <summary>A payload checked by its kind's handler: the stored form, and what the policy's condition is evaluated against.</summary>
/// <param name="NeedsApproval">False for a change applied as soon as it is submitted (an edit of minor fields).</param>
/// <param name="Conflict">A valid payload the request can't take now, as a 409's code; nothing is saved.</param>
public sealed record CheckedPayload(string Payload, ApprovalFacts Facts, bool NeedsApproval = true, string? Conflict = null);

/// <summary>What a kind's handler checks: the payload and reason as sent, trimmed.</summary>
/// <param name="ForSubmit">A draft needs only a well-formed payload; submitting needs a complete, valid one.</param>
public sealed record ChangeRequestDraft(JsonElement? Payload, string? ReasonCode, string? ReasonText, ChangeRequestTarget Target, bool ForSubmit);

/// <summary>What someone needs to create and submit a change request on a request.</summary>
/// <param name="CreatorOnly">Also only the person who created the request.</param>
/// <param name="AlsoNeeds">A second permission it needs.</param>
public sealed record ChangeRequestAccess(string Permission, bool CreatorOnly = false, string? AlsoNeeds = null)
{
    /// <summary>The refusal for this user, or null when they may.</summary>
    public ChangeRequestResult<T>? Refusal<T>(ChangeRequestTarget target, int userId, ICurrentPermissions permissions)
        where T : class =>
        !permissions.Has(Permission) ? ChangeRequestResult<T>.RefusedFor(Permission)
        : AlsoNeeds is { } other && !permissions.Has(other) ? ChangeRequestResult<T>.RefusedFor(other)
        : CreatorOnly && target.CreatedBy != userId ? ChangeRequestResult<T>.Forbidden(ChangeRequestCodes.NotYours)
        : null;
}

/// <summary>One field a change request changes, with names for ids.</summary>
/// <param name="Before">Null when it isn't known (a rejected or withdrawn change).</param>
public sealed record ChangeRequestFieldView(string Field, EditValueView? Before, EditValueView After);

/// <summary>What applying produced: a conflict code that refuses the final approval, or the values replaced (JSON).</summary>
public sealed record ApplyResult(string? ConflictCode, string? Before)
{
    public static ApplyResult Refused(string code) => new(code, null);

    public static ApplyResult Applied(string? before) => new(null, before);
}

/// <summary>
/// One kind of change request (Edit, Reschedule, Escalation, Cancellation, Reopen): its payload, permission and what applying it
/// does. Registered by Parts B to E; a kind without a handler can't be created.
/// </summary>
public interface IChangeRequestKindHandler
{
    ChangeRequestKind Kind { get; }

    /// <summary>What its approval policies are for; null for Escalation, which isn't approved.</summary>
    ApprovalActionType? ActionType { get; }

    /// <summary>Who may create and submit one on this request.</summary>
    ChangeRequestAccess AccessFor(ChangeRequestTarget target);

    int PayloadVersion { get; }

    /// <summary>The request statuses that can take one; a closed status only for Reopen.</summary>
    bool AllowsStage(MedicalRequestStage stage);

    /// <summary>
    /// Checks the payload and reason against the request, inside the session's transaction. Adds field errors and
    /// returns null when they aren't valid.
    /// </summary>
    Task<CheckedPayload?> CheckAsync(ChangeRequestDraft draft, FieldErrors errors, CancellationToken cancellationToken);

    /// <summary>Applies the change at the final approval (or on submitting, when it needs none), inside the session's transaction; nothing is saved on a conflict.</summary>
    Task<ApplyResult> ApplyAsync(IChangeRequestSession session, ChangeRequest changeRequest, ChangeRequestTarget target, int by, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>The fields it changes, for the change request's page; none for a kind whose payload speaks for itself.</summary>
    Task<IReadOnlyList<ChangeRequestFieldView>> DescribeAsync(ChangeRequest changeRequest, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ChangeRequestFieldView>>([]);

    /// <summary>What it affects, for its approvers; null for a kind that shows it only while asking.</summary>
    Task<IReadOnlyList<ImpactCheckView>?> ImpactAsync(ChangeRequest changeRequest, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ImpactCheckView>?>(null);
}

/// <summary>The change request commands' database work (Infrastructure, Module A2): one unit of work for the session's client.</summary>
public interface IChangeRequestStore
{
    Task<IChangeRequestSession> BeginAsync(CancellationToken cancellationToken);
}

/// <summary>Rows are loaded for update (<c>FOR UPDATE</c>). Disposing without <see cref="CommitAsync"/> rolls back.</summary>
public interface IChangeRequestSession : IAsyncDisposable
{
    /// <summary>The request, locked, when <paramref name="userId"/> may open it (including as an approver named on one of its steps); else null.</summary>
    Task<ChangeRequestTarget?> RequestAsync(int requestId, int userId, CancellationToken cancellationToken);

    Task<ChangeRequest?> ChangeRequestAsync(int changeRequestId, CancellationToken cancellationToken);

    /// <summary>The change request created or submitted with this key.</summary>
    Task<ChangeRequest?> ChangeRequestByKeyAsync(Guid key, CancellationToken cancellationToken);

    /// <summary>The kinds and statuses of the request's change requests that aren't finished, apart from <paramref name="exceptId"/>.</summary>
    Task<IReadOnlyList<(ChangeRequestKind Kind, ChangeRequestStatus Status)>> UnfinishedAsync(int requestId, int exceptId, CancellationToken cancellationToken);

    /// <summary>Whether <paramref name="userId"/> already has a draft of this kind on the request, apart from <paramref name="exceptId"/>.</summary>
    Task<bool> HasDraftAsync(int requestId, ChangeRequestKind kind, int userId, int exceptId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(ApprovalActionType action, CancellationToken cancellationToken);

    Task<ApprovalInstance?> InstanceAsync(int instanceId, CancellationToken cancellationToken);

    Task<ApprovalStepDecision?> DecisionByKeyAsync(Guid key, CancellationToken cancellationToken);

    /// <summary>The user's role codes in the session's client.</summary>
    Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken);

    /// <summary>The active users of the client who fit a step.</summary>
    Task<IReadOnlyList<int>> ApproverUserIdsAsync(ApprovalStepSpec step, CancellationToken cancellationToken);

    /// <summary>The client's active escalation levels.</summary>
    Task<IReadOnlyList<EscalationLevel>> EscalationLevelsAsync(CancellationToken cancellationToken);

    /// <summary>What happened to an escalation, oldest first.</summary>
    Task<IReadOnlyList<EscalationEvent>> EscalationEventsAsync(int changeRequestId, CancellationToken cancellationToken);

    Task<EscalationEvent?> EscalationEventByKeyAsync(Guid key, CancellationToken cancellationToken);

    void Add(object entity);

    Task SaveAsync(CancellationToken cancellationToken);

    Task CommitAsync(CancellationToken cancellationToken);
}

public interface IChangeRequestCommands
{
    Task<ChangeRequestResult<ChangeRequestChange>> CreateAsync(int requestId, CreateChangeRequestInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ChangeRequestResult<ChangeRequestChange>> UpdateDraftAsync(int changeRequestId, UpdateChangeRequestInput input, CancellationToken cancellationToken);

    Task<ChangeRequestResult<ChangeRequestChange>> SubmitAsync(int changeRequestId, SubmitChangeRequestInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ChangeRequestResult<ChangeRequestChange>> WithdrawAsync(int changeRequestId, WithdrawChangeRequestInput input, CancellationToken cancellationToken);

    Task<ChangeRequestResult<ChangeRequestChange>> DecideAsync(int instanceId, int level, ApprovalDecisionKind decision, DecideStepInput input, string? idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>The change request commands. Every refusal saves nothing.</summary>
public sealed class ChangeRequestService(
    IEnumerable<IChangeRequestKindHandler> handlers,
    IChangeRequestStore store,
    IRequestJournal journal,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IChangeRequestCommands
{
    public const string ReasonCodeOther = "other";
    public const string IdempotencyKeyRequired = "Send an Idempotency-Key header (a UUID).";
    public const string ReasonTextTooLong = "Use at most 500 characters.";
    public const string ReasonCodeRequired = "Choose a reason.";
    public const string NoteRequired = "Explain the reason in a note.";

    private readonly Dictionary<ChangeRequestKind, IChangeRequestKindHandler> _handlers = handlers.ToDictionary(h => h.Kind);

    public async Task<ChangeRequestResult<ChangeRequestChange>> CreateAsync(int requestId, CreateChangeRequestInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (UserId() is not { } userId)
        {
            return ChangeRequestResult<ChangeRequestChange>.NotFound;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        IChangeRequestKindHandler? handler = null;
        if (!Enum.TryParse<ChangeRequestKind>(input.Kind, ignoreCase: false, out var kind) || !_handlers.TryGetValue(kind, out handler))
        {
            errors.Add(ChangeRequestFields.Kind, "Choose a kind of change this request can take.");
        }

        Reason(input.ReasonCode, input.ReasonText, errors);
        if (!errors.IsEmpty)
        {
            return ChangeRequestResult<ChangeRequestChange>.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.ChangeRequestByKeyAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.MedicalRequestId == requestId && earlier.IdempotencyKey == key
                ? ChangeRequestResult<ChangeRequestChange>.Replay(Change(earlier, null))
                : ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.KeyReused);
        }

        var target = await session.RequestAsync(requestId, userId, cancellationToken);
        if (target is null || target.Stage == MedicalRequestStage.Draft)
        {
            return ChangeRequestResult<ChangeRequestChange>.NotFound;
        }

        if (Refusal(handler!, target, userId) is { } refusal)
        {
            return refusal;
        }

        var payload = await handler!.CheckAsync(
            new ChangeRequestDraft(input.Payload, Trimmed(input.ReasonCode), Trimmed(input.ReasonText), target, input.Submit), errors, cancellationToken);
        if (payload is null || !errors.IsEmpty)
        {
            return ChangeRequestResult<ChangeRequestChange>.Invalid(errors);
        }

        if (payload.Conflict is { } conflict)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(conflict, requestId);
        }

        if (!input.Submit && await session.HasDraftAsync(requestId, kind, userId, exceptId: 0, cancellationToken))
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.DraftExists);
        }

        var changeRequest = ChangeRequest.Draft(
            target.ClientId, requestId, kind, handler.PayloadVersion, payload.Payload, Trimmed(input.ReasonCode), Trimmed(input.ReasonText), key);
        session.Add(changeRequest);
        await session.SaveAsync(cancellationToken);
        if (!input.Submit)
        {
            await session.CommitAsync(cancellationToken);
            return ChangeRequestResult<ChangeRequestChange>.Ok(Change(changeRequest, null));
        }

        return await SubmitCoreAsync(session, handler, changeRequest, target, payload, userId, submitKey: null, input.RequestVersion, cancellationToken);
    }

    public async Task<ChangeRequestResult<ChangeRequestChange>> UpdateDraftAsync(int changeRequestId, UpdateChangeRequestInput input, CancellationToken cancellationToken)
    {
        if (UserId() is not { } userId)
        {
            return ChangeRequestResult<ChangeRequestChange>.NotFound;
        }

        var errors = new FieldErrors();
        Reason(input.ReasonCode, input.ReasonText, errors);
        if (!errors.IsEmpty)
        {
            return ChangeRequestResult<ChangeRequestChange>.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        var (refusal, changeRequest, target, handler) = await OwnAsync(session, changeRequestId, userId, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        if (changeRequest!.Status != ChangeRequestStatus.Draft)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.NotDraft);
        }

        if (input.Version != changeRequest.Version)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.StaleVersion);
        }

        var payload = await handler!.CheckAsync(
            new ChangeRequestDraft(input.Payload, Trimmed(input.ReasonCode), Trimmed(input.ReasonText), target!, ForSubmit: false), errors, cancellationToken);
        if (payload is null || !errors.IsEmpty)
        {
            return ChangeRequestResult<ChangeRequestChange>.Invalid(errors);
        }

        changeRequest.Revise(payload.Payload, Trimmed(input.ReasonCode), Trimmed(input.ReasonText));
        await session.CommitAsync(cancellationToken);
        return ChangeRequestResult<ChangeRequestChange>.Ok(Change(changeRequest, null));
    }

    public async Task<ChangeRequestResult<ChangeRequestChange>> SubmitAsync(int changeRequestId, SubmitChangeRequestInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (UserId() is not { } userId)
        {
            return ChangeRequestResult<ChangeRequestChange>.NotFound;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        if (!errors.IsEmpty)
        {
            return ChangeRequestResult<ChangeRequestChange>.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.ChangeRequestByKeyAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.Id == changeRequestId && earlier.SubmitIdempotencyKey == key
                ? ChangeRequestResult<ChangeRequestChange>.Replay(Change(earlier, null))
                : ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.KeyReused);
        }

        var (refusal, changeRequest, target, handler) = await OwnAsync(session, changeRequestId, userId, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        if (changeRequest!.Status != ChangeRequestStatus.Draft)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.NotDraft);
        }

        if (input.Version != changeRequest.Version)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.StaleVersion);
        }

        if (Refusal(handler!, target!, userId) is { } notAllowed)
        {
            return notAllowed;
        }

        var payload = await handler!.CheckAsync(
            new ChangeRequestDraft(Parse(changeRequest.Payload), changeRequest.ReasonCode, changeRequest.ReasonText, target!, ForSubmit: true), errors, cancellationToken);
        if (payload is null || !errors.IsEmpty)
        {
            return ChangeRequestResult<ChangeRequestChange>.Invalid(errors);
        }

        if (payload.Conflict is { } conflict)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(conflict, target!.RequestId);
        }

        changeRequest.Revise(payload.Payload, changeRequest.ReasonCode, changeRequest.ReasonText);
        return await SubmitCoreAsync(session, handler, changeRequest, target!, payload, userId, key, input.RequestVersion, cancellationToken);
    }

    public async Task<ChangeRequestResult<ChangeRequestChange>> WithdrawAsync(int changeRequestId, WithdrawChangeRequestInput input, CancellationToken cancellationToken)
    {
        if (UserId() is not { } userId)
        {
            return ChangeRequestResult<ChangeRequestChange>.NotFound;
        }

        await using var session = await store.BeginAsync(cancellationToken);
        var changeRequest = await session.ChangeRequestAsync(changeRequestId, cancellationToken);
        if (changeRequest is null || await session.RequestAsync(changeRequest.MedicalRequestId, userId, cancellationToken) is null)
        {
            return ChangeRequestResult<ChangeRequestChange>.NotFound;
        }

        var own = changeRequest.Requester == userId;
        if (!own && (changeRequest.Status == ChangeRequestStatus.Draft || !permissions.Has(Permissions.MedicalRequestsWithdrawChangeRequest)))
        {
            // Someone else's draft is never theirs to touch; a submitted one needs the permission.
            return ChangeRequestResult<ChangeRequestChange>.Forbidden(ChangeRequestCodes.NotYours);
        }

        if (!changeRequest.CanMoveTo(ChangeRequestStatus.Withdrawn))
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.NotPending);
        }

        if (input.Version != changeRequest.Version)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.StaleVersion);
        }

        var now = clock.GetUtcNow();
        ApprovalInstance? instance = null;
        if (changeRequest.ApprovalInstanceId is { } instanceId && await session.InstanceAsync(instanceId, cancellationToken) is { IsPending: true } pending)
        {
            pending.Withdraw(now);
            instance = pending;
        }

        var wasDraft = changeRequest.Status == ChangeRequestStatus.Draft;
        changeRequest.Withdraw(userId, now);
        if (!wasDraft && changeRequest.IsEscalation)
        {
            // Its events are journalled from their own table; who had it is told that they no longer do.
            var assignment = EscalationAssignment.Current(await session.EscalationEventsAsync(changeRequest.Id, cancellationToken));
            session.Add(EscalationEvent.Of(changeRequest, EscalationEventKind.Withdrawn, userId, now));
            await EscalationLifecycle.NotifyAsync(session, changeRequest, assignment, ended: true, userId, cancellationToken);
        }
        else if (!wasDraft)
        {
            Journal(changeRequest, RequestEventCodes.ChangeRequestWithdrawn);
        }

        await session.CommitAsync(cancellationToken);
        return ChangeRequestResult<ChangeRequestChange>.Ok(Change(changeRequest, instance));
    }

    public async Task<ChangeRequestResult<ChangeRequestChange>> DecideAsync(
        int instanceId, int level, ApprovalDecisionKind decision, DecideStepInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (UserId() is not { } userId)
        {
            return ChangeRequestResult<ChangeRequestChange>.NotFound;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        var note = Trimmed(input.Note);
        var reasonCode = Trimmed(input.ReasonCode);
        if (note is { Length: > ApprovalStepDecision.NoteMaxLength })
        {
            errors.Add(ChangeRequestFields.Note, ReasonTextTooLong);
        }

        if (decision == ApprovalDecisionKind.Rejected)
        {
            if (reasonCode is null || reasonCode.Length > ApprovalStepDecision.ReasonCodeMaxLength)
            {
                errors.Add(ChangeRequestFields.ReasonCode, ReasonCodeRequired);
            }
            else if (reasonCode == ReasonCodeOther && note is null)
            {
                errors.Add(ChangeRequestFields.Note, NoteRequired);
            }
        }

        AcknowledgementSource? source = null;
        if (input.Source is not null)
        {
            if (decision == ApprovalDecisionKind.Acknowledged && Enum.TryParse<AcknowledgementSource>(input.Source, ignoreCase: false, out var parsed))
            {
                source = parsed;
            }
            else
            {
                errors.Add(ChangeRequestFields.Source, "Choose Email, Phone or In person for an acknowledgement.");
            }
        }

        if (!errors.IsEmpty)
        {
            return ChangeRequestResult<ChangeRequestChange>.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.DecisionByKeyAsync(key, cancellationToken) is { } earlier)
        {
            if (earlier.InstanceId != instanceId || earlier.Level != level || earlier.Decision != decision)
            {
                return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.KeyReused);
            }

            var replayInstance = await session.InstanceAsync(instanceId, cancellationToken);
            var replayRequest = replayInstance is null ? null : await session.ChangeRequestAsync(replayInstance.ChangeRequestId!.Value, cancellationToken);
            return replayRequest is null
                ? ChangeRequestResult<ChangeRequestChange>.NotFound
                : ChangeRequestResult<ChangeRequestChange>.Replay(Change(replayRequest, replayInstance));
        }

        var instance = await session.InstanceAsync(instanceId, cancellationToken);
        var changeRequest = instance is null ? null : await session.ChangeRequestAsync(instance.ChangeRequestId!.Value, cancellationToken);
        var target = changeRequest is null ? null : await session.RequestAsync(changeRequest.MedicalRequestId, userId, cancellationToken);
        if (target is null || !_handlers.TryGetValue(changeRequest!.Kind, out var handler))
        {
            return ChangeRequestResult<ChangeRequestChange>.NotFound;
        }

        var approver = new Approver(userId, await session.RoleCodesAsync(userId, cancellationToken));
        switch (ApprovalEngine.Check(instance!, level, decision, approver, changeRequest.Requester))
        {
            case DecisionCheck.Finished:
                return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.ApprovalFinished);
            case DecisionCheck.NotActive:
                return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.StepNotActive);
            case DecisionCheck.OwnChangeRequest:
                return ChangeRequestResult<ChangeRequestChange>.Forbidden(ChangeRequestCodes.OwnChangeRequest);
            case DecisionCheck.NotApprover:
                return ChangeRequestResult<ChangeRequestChange>.Forbidden(ChangeRequestCodes.NotApprover);
            case DecisionCheck.WrongKind:
                errors.Add(ChangeRequestFields.Kind, "This step takes another kind of decision.");
                return ChangeRequestResult<ChangeRequestChange>.Invalid(errors);
        }

        if (input.Version != instance!.Version)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.StaleVersion);
        }

        // A request past the kind's statuses can still have the change rejected; only applying it is refused.
        if (target.Closed && !handler.AllowsStage(target.Stage))
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.RequestClosed, target.RequestId);
        }

        var now = clock.GetUtcNow();
        session.Add(new ApprovalStepDecision
        {
            ClientId = instance.ClientId,
            InstanceId = instance.Id,
            Level = level,
            Decision = decision,
            ReasonCode = decision == ApprovalDecisionKind.Rejected ? reasonCode : null,
            Note = note,
            Source = source,
            ContactId = source is null ? null : input.ContactId,
            DecidedBy = userId,
            DecidedAt = now,
            IdempotencyKey = key,
        });

        var finished = instance.Record(decision, now);
        Journal(changeRequest, decision switch
        {
            ApprovalDecisionKind.Approved => RequestEventCodes.ChangeRequestStepApproved,
            ApprovalDecisionKind.Acknowledged => RequestEventCodes.ChangeRequestStepAcknowledged,
            _ => RequestEventCodes.ChangeRequestStepRejected,
        }, level, decision == ApprovalDecisionKind.Rejected ? reasonCode : null);

        if (instance.Status == ApprovalInstanceStatus.Rejected)
        {
            changeRequest.Reject(userId, now);
            Notify(session, changeRequest, NotificationKind.ApprovalDecided, [changeRequest.Requester]);
        }
        else if (finished)
        {
            var applied = await handler.ApplyAsync(session, changeRequest, target, userId, now, cancellationToken);
            if (applied.ConflictCode is { } conflict)
            {
                // Nothing is saved: the approver can reject it, or the requester withdraw it (decision 3).
                return ChangeRequestResult<ChangeRequestChange>.Conflict(conflict, target.RequestId);
            }

            changeRequest.Apply(userId, now, applied.Before);
            Journal(changeRequest, RequestEventCodes.ChangeRequestApplied);
            Notify(session, changeRequest, NotificationKind.ApprovalDecided, [changeRequest.Requester]);
        }
        else
        {
            await NotifyApproversAsync(session, changeRequest, instance, cancellationToken);
        }

        await session.CommitAsync(cancellationToken);
        return ChangeRequestResult<ChangeRequestChange>.Ok(Change(changeRequest, instance));
    }

    private async Task<ChangeRequestResult<ChangeRequestChange>> SubmitCoreAsync(
        IChangeRequestSession session,
        IChangeRequestKindHandler handler,
        ChangeRequest changeRequest,
        ChangeRequestTarget target,
        CheckedPayload payload,
        int userId,
        Guid? submitKey,
        uint? requestVersion,
        CancellationToken cancellationToken)
    {
        if (requestVersion is null)
        {
            var errors = new FieldErrors();
            errors.Add(ChangeRequestFields.RequestVersion, MedicalRequestDraftValidator.VersionRequired);
            return ChangeRequestResult<ChangeRequestChange>.Invalid(errors);
        }

        if (requestVersion != target.Version)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.StaleVersion);
        }

        if (ChangeRequestConflicts.Check(changeRequest.Kind, await session.UnfinishedAsync(target.RequestId, changeRequest.Id, cancellationToken)) is { } conflict)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(conflict);
        }

        var now = clock.GetUtcNow();
        if (changeRequest.IsEscalation)
        {
            if (await EscalationLifecycle.OpenAsync(
                    session, changeRequest, target, userId, submitKey, await calendars.GetAsync(cancellationToken), now, cancellationToken) is { } cannotOpen)
            {
                return ChangeRequestResult<ChangeRequestChange>.Conflict(cannotOpen);
            }

            await session.CommitAsync(cancellationToken);
            return ChangeRequestResult<ChangeRequestChange>.Ok(Change(changeRequest, null));
        }

        if (!payload.NeedsApproval)
        {
            // No approval, no notices: the change's own journal row and version record it, as for Part 1's edit.
            var applied = await handler.ApplyAsync(session, changeRequest, target, userId, now, cancellationToken);
            if (applied.ConflictCode is { } refused)
            {
                return ChangeRequestResult<ChangeRequestChange>.Conflict(refused, target.RequestId);
            }

            changeRequest.Submit(userId, now, submitKey);
            changeRequest.Apply(userId, now, applied.Before);
            await session.CommitAsync(cancellationToken);
            return ChangeRequestResult<ChangeRequestChange>.Ok(Change(changeRequest, null));
        }

        var facts = payload.Facts with { RequestApproved = payload.Facts.RequestApproved || target.Approved };
        var action = handler.ActionType ?? throw new InvalidOperationException($"{handler.Kind} has no approval policies.");
        var policy = ApprovalEngine.Resolve(await session.PoliciesAsync(action, cancellationToken), action, facts);
        if (policy is null)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ApprovalEngine.NoPolicy);
        }

        if (ApprovalEngine.CannotStart(policy) is { } cannot)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(cannot);
        }

        var instance = ApprovalInstance.Start(target.ClientId, target.RequestId, changeRequest.Id, policy.Id, [.. policy.Steps.Select(s => s.ToSpec())], now);
        session.Add(instance);
        await session.SaveAsync(cancellationToken);

        changeRequest.Submit(userId, now, submitKey, instance.Id);
        changeRequest.ParentStepKey = ChangeRequestSubEvents.ParentKeyFor(target.Stage);
        Journal(changeRequest, RequestEventCodes.ChangeRequestSubmitted, level: null, reasonCode: changeRequest.ReasonCode);
        await NotifyApproversAsync(session, changeRequest, instance, cancellationToken);
        await session.CommitAsync(cancellationToken);
        return ChangeRequestResult<ChangeRequestChange>.Ok(Change(changeRequest, instance));
    }

    /// <summary>Who may, then the request's status: <c>request-closed</c>, or <c>wrong-status</c> when it is still open.</summary>
    private ChangeRequestResult<ChangeRequestChange>? Refusal(IChangeRequestKindHandler handler, ChangeRequestTarget target, int userId) =>
        handler.AccessFor(target).Refusal<ChangeRequestChange>(target, userId, permissions)
        ?? (handler.AllowsStage(target.Stage)
            ? null
            : ChangeRequestResult<ChangeRequestChange>.Conflict(target.Closed ? ChangeRequestCodes.RequestClosed : ChangeRequestCodes.WrongStatus, target.RequestId));

    /// <summary>The change request when its requester is this user and they may still open the request.</summary>
    private async Task<(ChangeRequestResult<ChangeRequestChange>? Refusal, ChangeRequest? ChangeRequest, ChangeRequestTarget? Target, IChangeRequestKindHandler? Handler)> OwnAsync(
        IChangeRequestSession session, int changeRequestId, int userId, CancellationToken cancellationToken)
    {
        var changeRequest = await session.ChangeRequestAsync(changeRequestId, cancellationToken);
        var target = changeRequest is null ? null : await session.RequestAsync(changeRequest.MedicalRequestId, userId, cancellationToken);
        if (target is null || !_handlers.TryGetValue(changeRequest!.Kind, out var handler))
        {
            return (ChangeRequestResult<ChangeRequestChange>.NotFound, null, null, null);
        }

        return changeRequest.Requester != userId
            ? (ChangeRequestResult<ChangeRequestChange>.Forbidden(ChangeRequestCodes.NotYours), null, null, null)
            : (null, changeRequest, target, handler);
    }

    private async Task NotifyApproversAsync(IChangeRequestSession session, ChangeRequest changeRequest, ApprovalInstance instance, CancellationToken cancellationToken)
    {
        if (instance.Current is not { } step)
        {
            return;
        }

        var userIds = await session.ApproverUserIdsAsync(step, cancellationToken);
        Notify(session, changeRequest, NotificationKind.ApprovalRequested, [.. userIds.Where(id => id != changeRequest.Requester).Cast<int?>()]);
    }

    internal static void Notify(IChangeRequestSession session, ChangeRequest changeRequest, NotificationKind kind, IEnumerable<int?> userIds)
    {
        foreach (var userId in userIds.OfType<int>().Distinct())
        {
            session.Add(new InAppNotification
            {
                ClientId = changeRequest.ClientId,
                UserId = userId,
                Kind = kind,
                MedicalRequestId = changeRequest.MedicalRequestId,
                ChangeRequestId = changeRequest.Id,
            });
        }
    }

    /// <summary>A journal row in the Actions category: ids, kind, level and reason code; never the reason or a note.</summary>
    private void Journal(ChangeRequest changeRequest, string code, int? level = null, string? reasonCode = null) =>
        journal.Append(RequestEventDraft.Of(
            changeRequest.MedicalRequestId,
            code,
            (EventParams.ChangeRequestId, changeRequest.Id),
            (EventParams.Kind, changeRequest.Kind.ToString()),
            (EventParams.Level, level),
            (EventParams.ReasonCode, reasonCode)));

    private int? UserId() => currentClient.ClientId is null ? null : currentUser.UserId;

    internal static ChangeRequestChange Change(ChangeRequest changeRequest, ApprovalInstance? instance) =>
        new(changeRequest.Id, changeRequest.Status, changeRequest.Version, changeRequest.ApprovalInstanceId, instance?.Version);

    internal static Guid Key(string? idempotencyKey, FieldErrors errors)
    {
        if (Guid.TryParseExact(idempotencyKey, "D", out var key))
        {
            return key;
        }

        errors.Add(ChangeRequestFields.IdempotencyKey, IdempotencyKeyRequired);
        return Guid.Empty;
    }

    private static void Reason(string? reasonCode, string? reasonText, FieldErrors errors)
    {
        if (Trimmed(reasonCode) is { Length: > ChangeRequest.ReasonCodeMaxLength })
        {
            errors.Add(ChangeRequestFields.ReasonCode, ReasonCodeRequired);
        }

        if (Trimmed(reasonText) is { Length: > ChangeRequest.ReasonTextMaxLength })
        {
            errors.Add(ChangeRequestFields.ReasonText, ReasonTextTooLong);
        }
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static JsonElement? Parse(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.Clone();
    }
}
