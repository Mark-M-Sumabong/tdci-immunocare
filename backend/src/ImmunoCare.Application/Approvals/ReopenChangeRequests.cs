using System.Globalization;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// Reopening a cancelled request (medical-request-actions.md, Part 2, decision 16): once approved, a new draft copied from it.

/// <summary>Configuration section "Reopen".</summary>
public sealed class ReopenSettings
{
    public const string Section = "Reopen";

    /// <summary>
    /// How many calendar days after its cancellation a request can still be reopened. The approval may take longer.
    /// TODO(business-review): 30 is a proposal.
    /// </summary>
    public int WithinDays { get; init; } = 30;
}

/// <summary>The request a reopening starts from.</summary>
/// <param name="CancelledAt">Null for a request cancelled before cancellations were recorded: it can't be reopened.</param>
/// <param name="ReopenedAs">The copy it already has.</param>
public sealed record ReopenableRequest(int RequestId, MedicalRequestStage Stage, DateTimeOffset? CancelledAt, ReopenedRequest? ReopenedAs);

/// <param name="Number">The draft's number, or the final one once it is submitted.</param>
public sealed record ReopenedRequest(int Id, string Number);

/// <summary>A reopening's database work (Infrastructure), for the session's client and in the change request's unit of work.</summary>
public interface IRequestReopenStore
{
    /// <summary>The request as it stands; who may see it is the caller's check. Null when it isn't the client's.</summary>
    Task<ReopenableRequest?> FindAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>Whether the code is one of the client's active reopen reasons.</summary>
    Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken);

    /// <summary>Saves <see cref="MedicalRequest.Reopen"/>'s draft as <paramref name="requesterId"/>'s own. Part of the caller's transaction.</summary>
    Task<ReopenedRequest> ReopenAsync(int requestId, int requesterId, DateOnly clientToday, CancellationToken cancellationToken);
}

public static class ReopenFields
{
    /// <summary>On the change request's page: the new request, once there is one.</summary>
    public const string ReopenedAs = "reopenedAs";
}

public static class ReopenRules
{
    /// <summary>The last day it can be asked for, on the client's calendar.</summary>
    public static DateOnly LastDay(DateTimeOffset cancelledAt, WorkingCalendar calendar, ReopenSettings settings) =>
        calendar.DateOf(cancelledAt).AddDays(settings.WithinDays);

    /// <summary>Why a cancelled request can't be reopened now, or null.</summary>
    public static string? Refusal(ReopenableRequest request, WorkingCalendar calendar, ReopenSettings settings, DateTimeOffset now) =>
        request.ReopenedAs is not null ? ChangeRequestCodes.AlreadyReopened
        : request.CancelledAt is not { } cancelledAt || calendar.DateOf(now) > LastDay(cancelledAt, calendar, settings) ? ChangeRequestCodes.ReopenExpired
        : null;
}

/// <summary>
/// The Reopen kind: always approved, and the only one a closed request takes. It has no payload. Its requester also needs
/// to be able to create requests, because the copy is theirs to complete and submit.
/// </summary>
public sealed class ReopenChangeHandler(
    IRequestReopenStore store, IRequestJournal journal, IWorkingCalendars calendars, ReopenSettings settings, TimeProvider clock) : IChangeRequestKindHandler
{
    private const string EmptyPayload = "{}";

    public ChangeRequestKind Kind => ChangeRequestKind.Reopen;

    public ApprovalActionType? ActionType => ApprovalActionType.Reopen;

    public int PayloadVersion => 1;

    public ChangeRequestAccess AccessFor(ChangeRequestTarget target) => new(Permissions.MedicalRequestsReopen, AlsoNeeds: Permissions.MedicalRequestsCreate);

    public bool AllowsStage(MedicalRequestStage stage) => stage == MedicalRequestStage.Cancelled;

    public async Task<CheckedPayload?> CheckAsync(ChangeRequestDraft draft, FieldErrors errors, CancellationToken cancellationToken)
    {
        if (draft.Payload is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } sent
            && (sent.ValueKind != JsonValueKind.Object || sent.EnumerateObject().Any()))
        {
            errors.Add(ChangeRequestFields.Payload, "Reopening takes only a reason.");
            return null;
        }

        if (!draft.ForSubmit)
        {
            return new CheckedPayload(EmptyPayload, new ApprovalFacts());
        }

        if (await store.FindAsync(draft.Target.RequestId, cancellationToken) is not { } request)
        {
            return null;
        }

        if (draft.ReasonCode is not { } reason)
        {
            errors.Add(ChangeRequestFields.ReasonCode, RescheduleRules.ReasonRequired);
        }
        else if (!await store.IsActiveReasonAsync(reason, cancellationToken))
        {
            errors.Add(ChangeRequestFields.ReasonCode, RescheduleRules.ReasonUnavailable);
        }
        else if (reason == ChangeReason.OtherCode && draft.ReasonText is null)
        {
            errors.Add(ChangeRequestFields.ReasonText, RescheduleMessages.NoteRequired);
        }

        return errors.IsEmpty
            ? new CheckedPayload(
                EmptyPayload, new ApprovalFacts(),
                Conflict: ReopenRules.Refusal(request, await calendars.GetAsync(cancellationToken), settings, clock.GetUtcNow()))
            : null;
    }

    public async Task<ApplyResult> ApplyAsync(
        IChangeRequestSession session, ChangeRequest changeRequest, ChangeRequestTarget target, int by, DateTimeOffset at, CancellationToken cancellationToken)
    {
        // The time limit isn't asked again: it was asked for in time, and the approver has now decided.
        if (changeRequest.Requester is not { } requester
            || await store.FindAsync(target.RequestId, cancellationToken) is not { Stage: MedicalRequestStage.Cancelled, ReopenedAs: null })
        {
            return ApplyResult.Refused(ChangeRequestCodes.CannotApply);
        }

        var today = (await calendars.GetAsync(cancellationToken)).DateOf(at);
        var copy = await store.ReopenAsync(target.RequestId, requester, today, cancellationToken);
        journal.Append(RequestEventDraft.Of(
            target.RequestId, RequestEventCodes.RequestReopened,
            (EventParams.ChangeRequestId, changeRequest.Id), (EventParams.Number, copy.Number)));
        return ApplyResult.Applied(null);
    }

    public async Task<IReadOnlyList<ChangeRequestFieldView>> DescribeAsync(ChangeRequest changeRequest, CancellationToken cancellationToken) =>
        changeRequest.Status == ChangeRequestStatus.Applied
        && (await store.FindAsync(changeRequest.MedicalRequestId, cancellationToken))?.ReopenedAs is { } copy
            ? [new ChangeRequestFieldView(ReopenFields.ReopenedAs, null, new EditValueView(copy.Id.ToString(CultureInfo.InvariantCulture), copy.Number))]
            : [];
}
