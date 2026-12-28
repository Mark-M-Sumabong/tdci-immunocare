using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// Deciding several new requests at once (medical-request-actions.md, Part 3, decision 4). Every item is its own decision
// through IRequestDecisions, with its own transaction, history, outbox message and audit entry: one that fails undoes
// nothing. Bulk approval also asks that the item's checklist passes in full, worked out again here.

public sealed record BulkDecisionItem(int RequestId, uint? Version);

/// <param name="Action"><c>approve</c> or <c>reject</c>.</param>
/// <param name="Reason">Required to reject, and recorded on each item.</param>
public sealed record BulkDecisionInput(string? Action, IReadOnlyList<BulkDecisionItem>? Items, string? Reason);

public enum BulkItemOutcome
{
    Decided,

    /// <summary>Not tried: <see cref="BulkItemResult.Code"/> says why.</summary>
    Skipped,

    /// <summary>Tried and refused.</summary>
    Failed,
}

public static class BulkCodes
{
    public const string TooManyItems = "too-many-items";
    public const string ChecklistNotPassed = "checklist-not-passed";
    public const string NotApprover = "not-approver";
    public const string AlreadyDecided = "already-decided";
    public const string NotFound = "not-found";

    /// <summary>Something went wrong with this item alone; nothing of it was saved.</summary>
    public const string Unexpected = "unexpected";
}

/// <param name="DecidedBy">For <see cref="BulkCodes.AlreadyDecided"/>: whose decision came first.</param>
/// <param name="Refusal">The access log's detail for a refused own request; ids only.</param>
/// <param name="Closed">The request was closed, which the access log keeps as for a single decision.</param>
/// <param name="Error">For <see cref="BulkCodes.Unexpected"/>, for the server's log.</param>
public sealed record BulkItemResult(
    int RequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<BulkItemOutcome>))] BulkItemOutcome Outcome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Code = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DecidedBy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? DecidedAt = null,
    [property: JsonIgnore] string? Refusal = null,
    [property: JsonIgnore] bool Closed = false,
    [property: JsonIgnore] Exception? Error = null);

public sealed record BulkCounts(int Decided, int Skipped, int Failed);

public sealed record BulkDecisionView(IReadOnlyList<BulkItemResult> Results, BulkCounts Counts);

/// <param name="Detail">The bulk action's own audit entry: the action and its counts, never the reason.</param>
public sealed record BulkDecisionAnswer(
    BulkDecisionView? View, IReadOnlyDictionary<string, string[]>? Errors = null, string? Code = null, string? Detail = null);

public interface IBulkDecisions
{
    /// <summary><c>POST approvals/bulk</c>.</summary>
    Task<BulkDecisionAnswer> DecideAsync(BulkDecisionInput input, string? idempotencyKey, CancellationToken cancellationToken);
}

public sealed class BulkDecisionService(IRequestDecisions decisions, IApprovalSummaries summaries) : IBulkDecisions
{
    public const int MaxItems = 25;
    public const string Approve = "approve";
    public const string Reject = "reject";
    public const string ActionMessage = "The action must be approve or reject.";
    public const string NoItems = "Choose at least one request.";
    public const string RepeatedItem = "A request is in the list more than once.";
    public const string VersionMissing = "Send each request's version.";
    public static readonly string TooMany = $"Choose at most {MaxItems} requests.";

    public async Task<BulkDecisionAnswer> DecideAsync(BulkDecisionInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            return Invalid(DecisionFields.IdempotencyKey, RequestDecisionService.IdempotencyKeyRequired, DecisionCodes.IdempotencyKey);
        }

        var approve = string.Equals(input.Action, Approve, StringComparison.Ordinal);
        if (!approve && !string.Equals(input.Action, Reject, StringComparison.Ordinal))
        {
            return Invalid("action", ActionMessage);
        }

        var items = input.Items ?? [];
        if (items.Count == 0)
        {
            return Invalid("items", NoItems);
        }

        if (items.Count > MaxItems)
        {
            return Invalid("items", TooMany, BulkCodes.TooManyItems);
        }

        // JSON can hold a null here, whatever the type says.
        if (items.Any(i => i?.Version is null))
        {
            return Invalid("items", VersionMissing);
        }

        if (items.Select(i => i.RequestId).Distinct().Count() != items.Count)
        {
            return Invalid("items", RepeatedItem);
        }

        // Checked once here, so a bad reason decides nothing rather than failing every item.
        var reason = MedicalRequestText.Normalize(input.Reason);
        if (!approve && (reason is null || reason.Length > MedicalRequestStatusChange.NoteMaxLength))
        {
            return Invalid(DecisionFields.Reason, reason is null ? RequestDecisionService.ReasonRequired : RequestDecisionService.TextTooLong);
        }

        var results = new List<BulkItemResult>(items.Count);
        foreach (var item in items)
        {
            try
            {
                results.Add(approve
                    ? await ApproveAsync(item, key, cancellationToken)
                    : Result(
                        item.RequestId,
                        await decisions.RejectAsync(
                            item.RequestId, new RejectInput(item.Version, reason), ItemKey(key, Reject, item.RequestId), cancellationToken)));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // The items before it are decided: the caller must still hear about them.
                results.Add(new BulkItemResult(item.RequestId, BulkItemOutcome.Failed, BulkCodes.Unexpected, Error: e));
            }
        }

        var counts = new BulkCounts(
            results.Count(r => r.Outcome == BulkItemOutcome.Decided),
            results.Count(r => r.Outcome == BulkItemOutcome.Skipped),
            results.Count(r => r.Outcome == BulkItemOutcome.Failed));
        return new BulkDecisionAnswer(
            new BulkDecisionView(results, counts),
            Detail: $"bulk {input.Action}: {counts.Decided} decided, {counts.Skipped} skipped, {counts.Failed} failed");
    }

    /// <summary>
    /// The key of one item's decision, derived from the bulk action's: sending the action again finds each decision
    /// already made instead of deciding twice. The action is part of it, so the same key can't approve and then reject.
    /// </summary>
    public static string ItemKey(Guid key, string action, int requestId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"bulk|{key:D}|{action}|{requestId}")));
        return new Guid(hash.AsSpan(0, 16)).ToString("D");
    }

    private async Task<BulkItemResult> ApproveAsync(BulkDecisionItem item, Guid key, CancellationToken cancellationToken)
    {
        // A request that isn't the viewer's to decide goes on to the decision, which gives the exact reason, or the same
        // answer again when this very action decided it before.
        var summary = await summaries.GetAsync(item.RequestId, cancellationToken);
        if (summary is { Outcome: ApprovalSummaryOutcome.Found, View: { } view })
        {
            // The checklist speaks for the version it was read at.
            if (view.Version != item.Version)
            {
                return new BulkItemResult(item.RequestId, BulkItemOutcome.Failed, DecisionCodes.StaleVersion);
            }

            if (!view.PassesInFull)
            {
                return new BulkItemResult(item.RequestId, BulkItemOutcome.Skipped, BulkCodes.ChecklistNotPassed);
            }
        }

        return Result(
            item.RequestId,
            await decisions.ApproveAsync(item.RequestId, new ApproveInput(item.Version, null), ItemKey(key, Approve, item.RequestId), cancellationToken));
    }

    private static BulkItemResult Result(int requestId, DecideResult result)
    {
        switch (result.Outcome)
        {
            case DecideOutcome.Decided or DecideOutcome.Replayed:
                return new BulkItemResult(requestId, BulkItemOutcome.Decided);
            case DecideOutcome.OwnRequest:
                return new BulkItemResult(requestId, BulkItemOutcome.Skipped, DecisionCodes.OwnRequest, Refusal: result.Refusal);
            case DecideOutcome.ClarificationOpen:
                return new BulkItemResult(requestId, BulkItemOutcome.Skipped, DecisionCodes.ClarificationOpen);
            case DecideOutcome.Forbidden:
                return new BulkItemResult(requestId, BulkItemOutcome.Skipped, BulkCodes.NotApprover);
            case DecideOutcome.NotPendingApproval:
                // Cancelled meanwhile has no decision, and keeps the decision service's own code.
                var closed = result.Code == ClosedRequests.Code;
                return result.Earlier is { } earlier
                    ? new BulkItemResult(requestId, BulkItemOutcome.Failed, BulkCodes.AlreadyDecided, earlier.DecidedByName, earlier.At, Closed: closed)
                    : new BulkItemResult(requestId, BulkItemOutcome.Failed, result.Code, Closed: closed);
            case DecideOutcome.NotFound:
                return new BulkItemResult(requestId, BulkItemOutcome.Failed, BulkCodes.NotFound);
            default:
                return new BulkItemResult(requestId, BulkItemOutcome.Failed, result.Code);
        }
    }

    private static BulkDecisionAnswer Invalid(string field, string message, string? code = null)
    {
        var errors = new FieldErrors();
        errors.Add(field, message);
        return new BulkDecisionAnswer(null, errors.ToDictionary(), code);
    }
}
