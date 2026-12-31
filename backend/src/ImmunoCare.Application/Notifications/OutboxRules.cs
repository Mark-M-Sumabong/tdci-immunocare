using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Notifications;

// Who is told about each outbox message (outbox-dispatcher.md, section 2). Pure rules: the database work is behind
// IOutboxDispatchStore.

/// <summary>Whom a message type is for.</summary>
public enum OutboxAudience
{
    /// <summary>Nobody: it is routine and on the request's timeline, or its writer already notified in the app.</summary>
    Nobody,

    /// <summary>Everyone who can approve the request, while it waits for approval.</summary>
    Approvers,

    /// <summary>The requester and the responsible person.</summary>
    RequestPeople,

    /// <summary>The crew member, who can't be reached yet: the message is left waiting. TODO(crew-notifications).</summary>
    CrewMember,
}

/// <param name="Kind">The notice's kind; null when nobody is notified.</param>
/// <param name="LatestVersion">The newest payload version this dispatcher reads; it reads the older ones too.</param>
public sealed record OutboxRule(string Type, OutboxAudience Audience, NotificationKind? Kind, int LatestVersion);

public static class OutboxRules
{
    /// <summary>Every message type. A unit test fails when a new one is missing here.</summary>
    public static readonly IReadOnlyList<OutboxRule> All =
    [
        new(MedicalRequestSubmittedEvent.Type, OutboxAudience.Approvers, NotificationKind.RequestSubmitted, MedicalRequestSubmittedEvent.PayloadVersion),
        new(MedicalRequestApprovedEvent.Type, OutboxAudience.RequestPeople, NotificationKind.RequestApproved, MedicalRequestApprovedEvent.PayloadVersion),
        new(MedicalRequestRejectedEvent.Type, OutboxAudience.RequestPeople, NotificationKind.RequestRejected, MedicalRequestRejectedEvent.PayloadVersion),
        new(MedicalRequestScheduledEvent.Type, OutboxAudience.RequestPeople, NotificationKind.RequestScheduled, MedicalRequestScheduledEvent.PayloadVersion),
        new(MedicalRequestRescheduledEvent.Type, OutboxAudience.RequestPeople, NotificationKind.RequestRescheduled, MedicalRequestRescheduledEvent.PayloadVersion),
        new(MedicalRequestCancelledEvent.Type, OutboxAudience.RequestPeople, NotificationKind.RequestCancelled, MedicalRequestCancelledEvent.PayloadVersion),
        new(MedicalRequestEditedEvent.Type, OutboxAudience.RequestPeople, NotificationKind.RequestEdited, MedicalRequestEditedEvent.PayloadVersion),
        new(MedicalClearanceRecordedEvent.Type, OutboxAudience.RequestPeople, NotificationKind.RequestResultsUpdated, MedicalClearanceRecordedEvent.PayloadVersion),
        new(MedicalRequestCompletedEvent.Type, OutboxAudience.RequestPeople, NotificationKind.RequestCompleted, MedicalRequestCompletedEvent.PayloadVersion),

        // Routine: several per examination, and on the timeline.
        new(MedicalRequestCheckedInEvent.Type, OutboxAudience.Nobody, null, MedicalRequestCheckedInEvent.PayloadVersion),
        new(MedicalRequestProgressUpdatedEvent.Type, OutboxAudience.Nobody, null, MedicalRequestProgressUpdatedEvent.PayloadVersion),

        // The command that wrote it notified the same people in the app, in its own transaction.
        new(EscalationOpenedEvent.Type, OutboxAudience.Nobody, null, EscalationOpenedEvent.PayloadVersion),
        new(ApproverNotifiedEvent.Type, OutboxAudience.Nobody, null, ApproverNotifiedEvent.PayloadVersion),
        new(TeamBroadcastEvent.Type, OutboxAudience.Nobody, null, TeamBroadcastEvent.PayloadVersion),
        new(ClarificationRequestedEvent.Type, OutboxAudience.Nobody, null, ClarificationRequestedEvent.PayloadVersion),
        new(ClarificationAnsweredEvent.Type, OutboxAudience.Nobody, null, ClarificationAnsweredEvent.PayloadVersion),
        new(ClarificationWithdrawnEvent.Type, OutboxAudience.Nobody, null, ClarificationWithdrawnEvent.PayloadVersion),
        new(CrewRecordUpdateRequestedEvent.Type, OutboxAudience.Nobody, null, CrewRecordUpdateRequestedEvent.PayloadVersion),
        new(DeploymentClearanceIssuedEvent.Type, OutboxAudience.Nobody, null, DeploymentClearanceIssuedEvent.PayloadVersion),

        new(CrewUpdateRequestedEvent.Type, OutboxAudience.CrewMember, null, CrewUpdateRequestedEvent.PayloadVersion),
        new(CrewReminderRequestedEvent.Type, OutboxAudience.CrewMember, null, CrewReminderRequestedEvent.PayloadVersion),
    ];

    private static readonly Dictionary<string, OutboxRule> ByType = All.ToDictionary(r => r.Type, StringComparer.Ordinal);

    /// <summary>The types the dispatcher takes. It never touches the others: crew messages, and types it doesn't know.</summary>
    public static readonly IReadOnlyList<string> Handled = [.. All.Where(r => r.Audience != OutboxAudience.CrewMember).Select(r => r.Type)];

    public static OutboxRule For(string type) => ByType[type];

    /// <summary>The waits after the first, second, … failed attempt; when they are used up, the message has failed.</summary>
    public static readonly IReadOnlyList<TimeSpan> RetryDelays =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(6)];

    /// <param name="failedAttempts">Failed attempts so far, with the one that just failed.</param>
    public static DateTimeOffset? RetryAt(int failedAttempts, DateTimeOffset now) =>
        failedAttempts <= RetryDelays.Count ? now + RetryDelays[failedAttempts - 1] : null;

    /// <summary>
    /// Who may be told, before checking who can open the request: each person once, never who did it, and never the
    /// requester of the change it came from, who was told in the app when it was decided.
    /// </summary>
    /// <param name="actor">Who did it: the message's creator.</param>
    public static IReadOnlyList<int> Candidates(
        OutboxAudience audience, OutboxRequest request, IReadOnlyList<int> approvers, int? actor, int? changeRequester)
    {
        IEnumerable<int?> people = audience switch
        {
            // Decided or cancelled meanwhile: nothing waits any more. The requester can't approve their own request.
            OutboxAudience.Approvers when request.Stage == MedicalRequestStage.PendingApproval =>
                approvers.Where(id => id != request.Requester).Cast<int?>(),
            OutboxAudience.RequestPeople => [request.Requester, request.Responsible],
            _ => [],
        };
        return [.. people.OfType<int>().Where(id => id != actor && id != changeRequester).Distinct()];
    }
}

/// <summary>What the dispatcher needs about the message's request.</summary>
/// <param name="Requester">Its submitter, or its creator.</param>
/// <param name="Responsible">The responsible person now.</param>
public sealed record OutboxRequest(MedicalRequestStage Stage, int? Requester, int? Responsible);

/// <summary>The ids the dispatcher reads from a payload; it ignores everything else in it.</summary>
public sealed record OutboxPayload(int ClientId, int RequestId, int? ChangeRequestId)
{
    /// <exception cref="OutboxMessageException">It isn't an object with the ids, or is for another client.</exception>
    public static OutboxPayload Read(string json, int messageClientId)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            // A submission's payload names the request "medicalRequestId".
            var request = root.TryGetProperty("requestId", out var id) ? id : root.GetProperty("medicalRequestId");
            var payload = new OutboxPayload(
                root.GetProperty("clientId").GetInt32(),
                request.GetInt32(),
                root.TryGetProperty("changeRequestId", out var change) && change.ValueKind != JsonValueKind.Null ? change.GetInt32() : null);
            return payload.ClientId == messageClientId ? payload : throw new OutboxMessageException(OutboxMessageException.ClientMismatch);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new OutboxMessageException(OutboxMessageException.InvalidPayload);
        }
    }
}

/// <summary>Something is wrong with the message itself, so trying again can't help.</summary>
/// <param name="code">Stored as the message's last error.</param>
public sealed class OutboxMessageException(string code) : Exception($"The outbox message can't be processed: {code}.")
{
    public const string InvalidPayload = "invalid-payload";
    public const string UnknownVersion = "unknown-payload-version";
    public const string ClientMismatch = "client-mismatch";

    public string Code { get; } = code;
}
