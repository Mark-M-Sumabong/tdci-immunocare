using System.Text.Json.Serialization;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The approval decision (medical-request-detail.md, section 9.3): POST /api/medical-requests/{id}/approve and /reject.

/// <summary>POST .../{id}/approve as the browser sends it. The idempotency key is a header.</summary>
/// <param name="Version">The request's concurrency token, from the page frame.</param>
/// <param name="Note">Optional, at most 500 characters.</param>
public sealed record ApproveInput(uint? Version, string? Note);

/// <summary>POST .../{id}/reject as the browser sends it.</summary>
/// <param name="Reason">Required, 1–500 characters. Kept in the append-only history; no medical details.</param>
public sealed record RejectInput(uint? Version, string? Reason);

public enum RequestDecision
{
    Approve,
    Reject,
}

/// <summary>The decision's field keys.</summary>
public static class DecisionFields
{
    public const string Version = "version";
    public const string Note = "note";
    public const string Reason = "reason";
    public const string IdempotencyKey = "idempotencyKey";
}

/// <summary>The <c>code</c> of a refused decision's problem (section 9.3).</summary>
public static class DecisionCodes
{
    public const string IdempotencyKey = "idempotency-key";
    public const string OwnRequest = "own-request";
    public const string NotPendingApproval = "not-pending-approval";
    public const string StaleVersion = "stale-version";
    public const string IdempotencyKeyReused = "idempotency-key-reused";

    /// <summary>Approve with needed documents missing, pending review or rejected (D4): 409 with <c>missing</c>.</summary>
    public const string DocumentsNotVerified = "documents-not-verified";

    /// <summary>A clarification still waits for its answer (medical-request-actions.md, X-16): 409.</summary>
    public const string ClarificationOpen = "clarification-open";
}

/// <summary>The 200 answer of a decision, and of its replay.</summary>
public sealed record DecisionResult(
    int Id,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    uint Version);

public enum DecideOutcome
{
    Decided,

    /// <summary>The same key already made the same decision on this request: the same answer again.</summary>
    Replayed,

    /// <summary>Field errors, or a missing or malformed key (<see cref="DecideResult.Code"/>).</summary>
    Invalid,

    NotFound,

    /// <summary>The viewer can't approve (the API's filter normally answers first).</summary>
    Forbidden,

    /// <summary>The viewer submitted the request (four-eyes rule): 403 <c>own-request</c>.</summary>
    OwnRequest,

    /// <summary>The request isn't pending approval (<c>not-pending-approval</c>) or is closed (<c>request-closed</c>): 409, with its current status.</summary>
    NotPendingApproval,

    StaleVersion,

    /// <summary>The key already made the other decision on this request.</summary>
    KeyReused,

    /// <summary>Approve only: a needed document isn't verified (D4): 409 <c>documents-not-verified</c>, with <see cref="DecideResult.Missing"/>.</summary>
    DocumentsNotVerified,

    /// <summary>A clarification waits for its answer (X-16): 409 <c>clarification-open</c>.</summary>
    ClarificationOpen,
}

/// <param name="Status">For <see cref="DecideOutcome.NotPendingApproval"/>: the request's current status.</param>
/// <param name="Refusal">For <see cref="DecideOutcome.OwnRequest"/>: the access log's detail, ids only.</param>
/// <param name="Missing">For <see cref="DecideOutcome.DocumentsNotVerified"/>: each needed document type and why.</param>
/// <param name="Earlier">For <see cref="DecideOutcome.NotPendingApproval"/>: the decision that came first; null when there was none, as after a cancellation.</param>
public sealed record DecideResult(
    DecideOutcome Outcome,
    DecisionResult? Result = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    MedicalRequestStage? Status = null,
    string? Refusal = null,
    IReadOnlyList<UnverifiedRequirement>? Missing = null,
    RequestDecisionFact? Earlier = null);

/// <summary>What the store reads about a request under the decision's row lock.</summary>
/// <param name="Submitter">Who submitted it (<see cref="MedicalRequest.Submitter"/>).</param>
public sealed record DecisionState(int Id, MedicalRequestStage Stage, uint Version, int? Submitter, int ClientId, int CrewMemberId);

/// <summary>A decision as the store applies it.</summary>
/// <param name="Text">The approval note (optional) or the rejection reason, already trimmed.</param>
public sealed record DecisionDetails(RequestDecision Decision, int DecidedBy, DateTimeOffset DecidedAt, string? Text, Guid IdempotencyKey);

/// <summary>An outbox message: its type, payload version and JSON payload (ids only).</summary>
public sealed record OutboxEvent(string Type, int PayloadVersion, string Payload);

/// <summary>The outbox message an approval writes. TODO(clinic-integration): its dispatcher hands the request to the clinic.</summary>
public sealed record MedicalRequestApprovedEvent(int RequestId, int ClientId, int CrewMemberId, int ApprovedBy, DateTimeOffset ApprovedAt)
{
    public const string Type = "MedicalRequestApproved";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, DecisionJson.Options));
}

/// <summary>The outbox message a rejection writes.</summary>
public sealed record MedicalRequestRejectedEvent(int RequestId, int ClientId, int CrewMemberId, int RejectedBy, DateTimeOffset RejectedAt)
{
    public const string Type = "MedicalRequestRejected";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, DecisionJson.Options));
}

internal static class DecisionJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

/// <summary>
/// The decision's database work (Infrastructure). Scoped to the session's client by the query filter; visibility
/// follows decision 8 for someone who can approve: any submitted request, and their own drafts.
/// </summary>
public interface IRequestDecisionStore
{
    /// <summary>
    /// Starts the transaction and locks the request row (<c>FOR UPDATE</c>) until it ends; null when the request
    /// isn't visible. Disposing the session without <see cref="IRequestDecisionSession.CommitAsync"/> rolls back.
    /// </summary>
    Task<IRequestDecisionSession?> BeginAsync(int requestId, int viewerUserId, CancellationToken cancellationToken);
}

/// <summary>One decision transaction.</summary>
public interface IRequestDecisionSession : IAsyncDisposable
{
    /// <summary>The request as read under the row lock.</summary>
    DecisionState State { get; }

    /// <summary>The status the transition with this key moved the request to; null when the key isn't used on it.</summary>
    Task<MedicalRequestStage?> StatusDecidedByAsync(Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>The decision already made on the request, for "Already decided by {name}" (X-17); null without one.</summary>
    Task<RequestDecisionFact?> EarlierDecisionAsync(CancellationToken cancellationToken) => Task.FromResult<RequestDecisionFact?>(null);

    /// <summary>Whether a clarification waits for its answer (X-16), read under the row lock. None can before Module C2.</summary>
    Task<bool> ClarificationOpenAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>
    /// D4: the needed requirements of the request's snapshot without a verified current document, read under the row
    /// lock (<see cref="DocumentReviewRules.Unverified"/>); empty when the request has no snapshot.
    /// </summary>
    Task<IReadOnlyList<UnverifiedRequirement>> UnverifiedDocumentsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Applies <see cref="MedicalRequest.Approve"/> or <see cref="MedicalRequest.Reject"/>, adds the outbox message,
    /// saves (the change history is written in the same save) and commits. Returns the request's new version.
    /// </summary>
    Task<uint> CommitAsync(DecisionDetails details, OutboxEvent outbox, CancellationToken cancellationToken);
}

/// <summary>Approve and reject. Implemented by <see cref="RequestDecisionService"/>.</summary>
public interface IRequestDecisions
{
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> header as sent (null when missing).</param>
    Task<DecideResult> ApproveAsync(int requestId, ApproveInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<DecideResult> RejectAsync(int requestId, RejectInput input, string? idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>
/// Approves or rejects a request pending approval in one transaction (section 9.3): row lock; then the key (a replay
/// answers the same again), the status, the four-eyes rule and the version; then the transition with its history row,
/// the outbox message and the change history. Anything refused saves nothing.
/// </summary>
public sealed class RequestDecisionService(
    IRequestDecisionStore store,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRequestDecisions
{
    public const string IdempotencyKeyRequired = "Send an Idempotency-Key header (a UUID) with the decision.";
    public const string ReasonRequired = "Enter the reason for rejecting the request.";
    public const string TextTooLong = "Use at most 500 characters.";

    public Task<DecideResult> ApproveAsync(int requestId, ApproveInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        DecideAsync(requestId, RequestDecision.Approve, input.Version, input.Note, idempotencyKey, cancellationToken);

    public Task<DecideResult> RejectAsync(int requestId, RejectInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        DecideAsync(requestId, RequestDecision.Reject, input.Version, input.Reason, idempotencyKey, cancellationToken);

    private async Task<DecideResult> DecideAsync(
        int requestId, RequestDecision decision, uint? version, string? text, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            var keyErrors = new FieldErrors();
            keyErrors.Add(DecisionFields.IdempotencyKey, IdempotencyKeyRequired);
            return new DecideResult(DecideOutcome.Invalid, Errors: keyErrors.ToDictionary(), Code: DecisionCodes.IdempotencyKey);
        }

        if (currentUser.UserId is not { } userId)
        {
            return new DecideResult(DecideOutcome.NotFound);
        }

        if (!permissions.Has(Permissions.MedicalRequestsApprove))
        {
            return new DecideResult(DecideOutcome.Forbidden);
        }

        var normalized = MedicalRequestText.Normalize(text);
        var errors = Validate(decision, version, normalized);
        if (!errors.IsEmpty)
        {
            return new DecideResult(DecideOutcome.Invalid, Errors: errors.ToDictionary());
        }

        await using var session = await store.BeginAsync(requestId, userId, cancellationToken);
        if (session is null)
        {
            return new DecideResult(DecideOutcome.NotFound);
        }

        var state = session.State;
        var decided = To(decision);
        if (await session.StatusDecidedByAsync(key, cancellationToken) is { } earlier)
        {
            // The status this key set; the request may have moved on since, but the answer is the original.
            return earlier == decided
                ? new DecideResult(DecideOutcome.Replayed, new DecisionResult(state.Id, earlier, state.Version))
                : new DecideResult(DecideOutcome.KeyReused, Code: DecisionCodes.IdempotencyKeyReused);
        }

        if (ClosedRequests.IsClosed(state.Stage))
        {
            return new DecideResult(
                DecideOutcome.NotPendingApproval, Code: ClosedRequests.Code, Status: state.Stage,
                Earlier: await session.EarlierDecisionAsync(cancellationToken));
        }

        if (state.Stage != MedicalRequestStage.PendingApproval)
        {
            return new DecideResult(
                DecideOutcome.NotPendingApproval, Code: DecisionCodes.NotPendingApproval, Status: state.Stage,
                Earlier: await session.EarlierDecisionAsync(cancellationToken));
        }

        if (state.Submitter == userId)
        {
            return new DecideResult(
                DecideOutcome.OwnRequest, Code: DecisionCodes.OwnRequest,
                Refusal: $"request {requestId}: {Verb(decision)} refused, {DecisionCodes.OwnRequest}");
        }

        // Before the version: the requester may be revising the request because of the question.
        if (await session.ClarificationOpenAsync(cancellationToken))
        {
            return new DecideResult(DecideOutcome.ClarificationOpen, Code: DecisionCodes.ClarificationOpen);
        }

        if (state.Version != version)
        {
            return new DecideResult(DecideOutcome.StaleVersion, Code: DecisionCodes.StaleVersion);
        }

        // D4: rejecting is always possible; approving needs every needed document verified.
        if (decision == RequestDecision.Approve && await session.UnverifiedDocumentsAsync(cancellationToken) is { Count: > 0 } missing)
        {
            return new DecideResult(DecideOutcome.DocumentsNotVerified, Code: DecisionCodes.DocumentsNotVerified, Missing: missing);
        }

        var now = clock.GetUtcNow();
        var outbox = decision == RequestDecision.Approve
            ? new MedicalRequestApprovedEvent(state.Id, state.ClientId, state.CrewMemberId, userId, now).ToOutbox()
            : new MedicalRequestRejectedEvent(state.Id, state.ClientId, state.CrewMemberId, userId, now).ToOutbox();
        var newVersion = await session.CommitAsync(new DecisionDetails(decision, userId, now, normalized, key), outbox, cancellationToken);
        return new DecideResult(DecideOutcome.Decided, new DecisionResult(state.Id, decided, newVersion));
    }

    private static FieldErrors Validate(RequestDecision decision, uint? version, string? text)
    {
        var errors = new FieldErrors();
        if (version is null)
        {
            errors.Add(DecisionFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        var field = decision == RequestDecision.Approve ? DecisionFields.Note : DecisionFields.Reason;
        if (decision == RequestDecision.Reject && text is null)
        {
            errors.Add(field, ReasonRequired);
        }
        else if (text?.Length > MedicalRequestStatusChange.NoteMaxLength)
        {
            errors.Add(field, TextTooLong);
        }

        return errors;
    }

    private static MedicalRequestStage To(RequestDecision decision) =>
        decision == RequestDecision.Approve ? MedicalRequestStage.Approved : MedicalRequestStage.Rejected;

    private static string Verb(RequestDecision decision) => decision == RequestDecision.Approve ? "approve" : "reject";
}
