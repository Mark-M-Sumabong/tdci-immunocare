using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Messaging;

/// <summary>
/// An event recorded in the same transaction as the change it describes, for a dispatcher to deliver later
/// (section 14.7). The payload carries ids only, never personal data. Not client-filtered (not
/// <see cref="IClientOwned"/>): a dispatcher reads every client's messages. It has the standard audit fields like
/// every table, so its insert (ids only) is in the change history.
/// </summary>
/// <remarks>
/// TODO(clinic-integration): a dispatcher that hands an approved request to the clinic, from the
/// <c>MedicalRequestApproved</c> messages the approval writes (medical-request-detail.md, section 9.3).
/// <c>MedicalRequestSubmitted</c> is for telling approvers (decision 1); <c>MedicalRequestRejected</c> for telling the requester.
/// It isn't built, and will keep its own deliveries: <see cref="ProcessedAt"/> is about telling people
/// (outbox-dispatcher.md). TODO(crew-notifications): the messages for the crew member wait, because the system has no
/// way to reach them.
/// </remarks>
public sealed class OutboxMessage : AuditableEntity
{
    public const int TypeMaxLength = 100;
    public const int LastErrorMaxLength = 1000;

    public int ClientId { get; set; }

    /// <summary>The event's name, e.g. <c>MedicalRequestSubmitted</c>.</summary>
    public required string Type { get; set; }

    /// <summary>The payload's shape version, so a dispatcher can read old messages after the shape changes.</summary>
    public int PayloadVersion { get; set; }

    /// <summary>JSON with ids only.</summary>
    public required string Payload { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>When the dispatcher finished with it, whatever the <see cref="Outcome"/>; null while waiting.</summary>
    public DateTimeOffset? ProcessedAt { get; private set; }

    /// <summary>How it ended; set together with <see cref="ProcessedAt"/>.</summary>
    public OutboxOutcome? Outcome { get; private set; }

    /// <summary>Failed attempts.</summary>
    public int Attempts { get; private set; }

    /// <summary>After a failed attempt: not tried again before this.</summary>
    public DateTimeOffset? NextAttemptAt { get; private set; }

    /// <summary>The last attempt's error, for operators: its type or a code, never its message, which could hold personal data.</summary>
    public string? LastError { get; private set; }

    public void Finish(OutboxOutcome outcome, DateTimeOffset at)
    {
        if (ProcessedAt is not null)
        {
            throw new InvalidOperationException($"Outbox message {Id} is already finished.");
        }

        ProcessedAt = at;
        Outcome = outcome;
        NextAttemptAt = null;
    }

    /// <summary>Records a failed attempt, to try again at <paramref name="retryAt"/>; without one it has failed for good.</summary>
    public void RecordFailure(string error, DateTimeOffset? retryAt, DateTimeOffset at)
    {
        Attempts++;
        LastError = error.Length <= LastErrorMaxLength ? error : error[..LastErrorMaxLength];
        if (retryAt is null)
        {
            Finish(OutboxOutcome.Failed, at);
        }
        else
        {
            NextAttemptAt = retryAt;
        }
    }
}

/// <summary>How the dispatcher finished with a message (outbox-dispatcher.md).</summary>
public enum OutboxOutcome
{
    /// <summary>At least one person was notified in the app.</summary>
    Notified,

    /// <summary>It is for people, but nobody was left to tell, e.g. the requester did it themself.</summary>
    NoRecipients,

    /// <summary>Its type needs no notice, or its writer already notified in the app.</summary>
    NotNeeded,

    /// <summary>Written before the dispatcher existed; closed unsent by the migration.</summary>
    Backlog,

    /// <summary>Too old to be news; closed unsent.</summary>
    Expired,

    /// <summary>Every attempt failed, or trying again can't help.</summary>
    Failed,
}
