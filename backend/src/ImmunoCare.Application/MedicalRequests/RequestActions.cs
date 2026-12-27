using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// Cancel (docs/architecture/medical-request-actions.md): POST /api/medical-requests/{id}/cancel and
// GET /api/medical-requests/{id}/cancel-reasons, while the request waits for approval. After that a cancellation is a
// change request too (Approvals/CancellationChangeRequests.cs), and this answers wrong-status. Edit is a change request (Approvals/RequestEdits.cs).

/// <summary>POST .../{id}/cancel as the browser sends it. The idempotency key is a header.</summary>
/// <param name="ReasonCode">A <see cref="CancelReason"/> code of the client (C3).</param>
/// <param name="Note">Optional, at most 500 characters; required with <c>other</c>. No medical details.</param>
public sealed record CancelInput(uint? Version, string? ReasonCode, string? Note);

/// <summary>The commands' field keys besides the Step 1 ones (<see cref="MedicalRequestFields"/>).</summary>
public static class ActionFields
{
    public const string Version = "version";
    public const string ReasonCode = "reasonCode";
    public const string Note = "note";
    public const string IdempotencyKey = "idempotencyKey";
}

/// <summary>The <c>code</c> of a refused command's problem. A closed request answers <see cref="ClosedRequests.Code"/>.</summary>
public static class ActionCodes
{
    public const string IdempotencyKey = DecisionCodes.IdempotencyKey;
    public const string WrongStatus = "wrong-status";
    public const string StaleVersion = DecisionCodes.StaleVersion;
    public const string IdempotencyKeyReused = DecisionCodes.IdempotencyKeyReused;
}

public enum ActionOutcome
{
    Done,

    /// <summary>The same key already did the same command on this request: the same answer again.</summary>
    Replayed,

    /// <summary>Field errors, or a missing or malformed key (<see cref="RequestActionResult.Code"/>).</summary>
    Invalid,

    /// <summary>Not found, another client's, or a request the viewer can't open (decision 8).</summary>
    NotFound,

    /// <summary>The viewer can open the request but may not do this to it (C2).</summary>
    Forbidden,

    /// <summary>
    /// Closed (<see cref="ClosedRequests.Code"/>) or past the stages the command allows (<c>wrong-status</c>): 409,
    /// with the current status.
    /// </summary>
    WrongStatus,

    StaleVersion,

    /// <summary>The key already did something else on this request.</summary>
    KeyReused,
}

/// <param name="Status">For <see cref="ActionOutcome.WrongStatus"/>: the request's current status.</param>
/// <param name="Refusal">For <see cref="ActionOutcome.Forbidden"/>: the access log's detail, ids only.</param>
public sealed record RequestActionResult(
    ActionOutcome Outcome,
    DecisionResult? Result = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    MedicalRequestStage? Status = null,
    string? Refusal = null);

/// <summary>A cancel reason as the dialog offers it (C3).</summary>
public sealed record CancelReasonView(string Code, string Name, bool RequiresNote);

/// <summary>What the store reads about a request under the command's row lock.</summary>
public sealed record ActionState(int Id, MedicalRequestStage Stage, uint Version, int? CreatedBy, int ClientId, int CrewMemberId);

/// <summary>The outbox message a cancellation writes (C4): ids and codes, never the note.</summary>
/// <param name="ChangeRequestId">Since version 2: the approved change request it came from, whose requester was told in the app.</param>
public sealed record MedicalRequestCancelledEvent(
    int RequestId, int ClientId, int CrewMemberId, string FromStatus, string ReasonCode, int CancelledBy, DateTimeOffset CancelledAt,
    int? ChangeRequestId = null)
{
    public const string Type = "MedicalRequestCancelled";
    public const int PayloadVersion = 2;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, ActionJson.Options));
}

/// <summary>The outbox message an edit writes (E5): which fields changed, never their values.</summary>
/// <param name="ChangeRequestId">Since version 2: the change request it came from, whose requester was told in the app.</param>
public sealed record MedicalRequestEditedEvent(
    int RequestId, int ClientId, int CrewMemberId, IReadOnlyList<string> ChangedFields, int EditedBy, DateTimeOffset EditedAt,
    int? ChangeRequestId = null)
{
    public const string Type = "MedicalRequestEdited";
    public const int PayloadVersion = 2;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, ActionJson.Options));
}

internal static class ActionJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

/// <summary>
/// Cancel's database work (Infrastructure). Scoped to the session's client by the query filter; visibility
/// follows decision 8: someone who can approve opens any submitted request, everyone opens their own.
/// </summary>
public interface IRequestActionStore
{
    /// <summary>
    /// Starts the transaction and locks the request row (<c>FOR UPDATE</c>) until it ends; null when the viewer can't
    /// open the request. Disposing the session without committing rolls back.
    /// </summary>
    Task<IRequestActionSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);

    /// <summary>Whether the viewer can open the request (decision 8), for the reasons lookup.</summary>
    Task<bool> CanOpenAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);

    /// <summary>The client's active cancel reasons, in display order.</summary>
    Task<IReadOnlyList<CancelReasonView>> CancelReasonsAsync(CancellationToken cancellationToken);
}

/// <summary>One Cancel transaction.</summary>
public interface IRequestActionSession : IAsyncDisposable
{
    ActionState State { get; }

    /// <summary>What this key already did on the request (any command); null when it is unused.</summary>
    Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Whether the code is one of the client's active cancel reasons.</summary>
    Task<bool> CancelReasonActiveAsync(string code, CancellationToken cancellationToken);

    /// <summary>Applies <see cref="MedicalRequest.Cancel"/>, adds the outbox message, saves and commits. Returns the new version.</summary>
    Task<uint> CommitCancelAsync(RequestCancellation cancellation, OutboxEvent outbox, CancellationToken cancellationToken);
}

/// <summary>Cancel. Implemented by <see cref="RequestActionService"/>.</summary>
public interface IRequestActions
{
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> header as sent (null when missing).</param>
    Task<RequestActionResult> CancelAsync(int requestId, CancelInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>The reasons the Cancel dialog offers; null when the viewer can't open the request.</summary>
    Task<IReadOnlyList<CancelReasonView>?> CancelReasonsAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>
/// Cancels a request in one transaction (medical-request-actions.md): row lock; then the key (a
/// replay answers the same again), who may, the status and the version; then the reasons or references; then the
/// change with its history, the outbox message and the change history. Anything refused saves nothing.
/// </summary>
public sealed class RequestActionService(
    IRequestActionStore store,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRequestActions
{
    public const string IdempotencyKeyRequired = "Send an Idempotency-Key header (a UUID) with the change.";
    public const string ChooseReason = "Choose why the request is cancelled.";
    public const string ReasonUnavailable = "This reason is not available.";
    public const string NoteRequired = "Say why the request is cancelled.";
    public const string NoteTooLong = "Use at most 500 characters.";

    public async Task<RequestActionResult> CancelAsync(int requestId, CancelInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (ParseKey(idempotencyKey) is not { } key)
        {
            return KeyMissing();
        }

        if (currentUser.UserId is not { } userId)
        {
            return new RequestActionResult(ActionOutcome.NotFound);
        }

        var code = input.ReasonCode?.Trim();
        var note = MedicalRequestText.Normalize(input.Note);
        var errors = new FieldErrors();
        RequireVersion(input.Version, errors);
        if (string.IsNullOrEmpty(code))
        {
            errors.Add(ActionFields.ReasonCode, ChooseReason);
        }
        else if (CancelReason.NeedsNote(code) && note is null)
        {
            errors.Add(ActionFields.Note, NoteRequired);
        }

        if (note?.Length > MedicalRequestStatusChange.NoteMaxLength)
        {
            errors.Add(ActionFields.Note, NoteTooLong);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        var canApprove = permissions.Has(Permissions.MedicalRequestsApprove);
        await using var session = await store.BeginAsync(requestId, userId, canApprove, cancellationToken);
        if (session is null)
        {
            return new RequestActionResult(ActionOutcome.NotFound);
        }

        var state = session.State;
        if (await session.KeyUseAsync(key, cancellationToken) is { } used)
        {
            return used == KeyUse.Cancel
                ? new RequestActionResult(ActionOutcome.Replayed, new DecisionResult(state.Id, MedicalRequestStage.Cancelled, state.Version))
                : new RequestActionResult(ActionOutcome.KeyReused, Code: ActionCodes.IdempotencyKeyReused);
        }

        // C2: the creator (who can create requests) or an approver.
        if (!(IsCreator(state, userId) || canApprove))
        {
            return Forbidden(requestId, "cancel");
        }

        if (Refused(state, MedicalRequest.CanCancel(state.Stage)) is { } refused)
        {
            return refused;
        }

        if (state.Version != input.Version)
        {
            return new RequestActionResult(ActionOutcome.StaleVersion, Code: ActionCodes.StaleVersion);
        }

        if (!await session.CancelReasonActiveAsync(code!, cancellationToken))
        {
            errors.Add(ActionFields.ReasonCode, ReasonUnavailable);
            return Invalid(errors);
        }

        var now = clock.GetUtcNow();
        var outbox = new MedicalRequestCancelledEvent(state.Id, state.ClientId, state.CrewMemberId, state.Stage.ToString(), code!, userId, now).ToOutbox();
        var version = await session.CommitCancelAsync(new RequestCancellation(userId, now, code!, note, key), outbox, cancellationToken);
        return new RequestActionResult(ActionOutcome.Done, new DecisionResult(state.Id, MedicalRequestStage.Cancelled, version));
    }

    public async Task<IReadOnlyList<CancelReasonView>?> CancelReasonsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId
            || !await store.CanOpenAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken))
        {
            return null;
        }

        return await store.CancelReasonsAsync(cancellationToken);
    }

    private bool IsCreator(ActionState state, int userId) =>
        state.CreatedBy == userId && permissions.Has(Permissions.MedicalRequestsCreate);

    /// <summary>Closed (<c>request-closed</c>, as every command answers) or another stage the command doesn't allow.</summary>
    private static RequestActionResult? Refused(ActionState state, bool allowed) =>
        ClosedRequests.IsClosed(state.Stage)
            ? new RequestActionResult(ActionOutcome.WrongStatus, Code: ClosedRequests.Code, Status: state.Stage)
            : allowed
                ? null
                : new RequestActionResult(ActionOutcome.WrongStatus, Code: ActionCodes.WrongStatus, Status: state.Stage);

    private static Guid? ParseKey(string? idempotencyKey) =>
        Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) && key != Guid.Empty ? key : null;

    private static RequestActionResult KeyMissing()
    {
        var errors = new FieldErrors();
        errors.Add(ActionFields.IdempotencyKey, IdempotencyKeyRequired);
        return new RequestActionResult(ActionOutcome.Invalid, Errors: errors.ToDictionary(), Code: ActionCodes.IdempotencyKey);
    }

    private static void RequireVersion(uint? version, FieldErrors errors)
    {
        if (version is null)
        {
            errors.Add(ActionFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }
    }

    private static RequestActionResult Invalid(FieldErrors errors) => new(ActionOutcome.Invalid, Errors: errors.ToDictionary());

    private static RequestActionResult Forbidden(int requestId, string command) =>
        new(ActionOutcome.Forbidden, Refusal: $"request {requestId}: {command} refused, not allowed");
}
