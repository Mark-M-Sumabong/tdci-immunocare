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
/// TODO(notifications): a dispatcher that notifies the requester and the crew member.
/// Neither is built; messages wait with <see cref="ProcessedAt"/> null until one is.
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

    /// <summary>When a dispatcher delivered it; null while waiting.</summary>
    public DateTimeOffset? ProcessedAt { get; set; }

    public int Attempts { get; set; }

    /// <summary>The last delivery error, for operators. Never personal data.</summary>
    public string? LastError { get; set; }
}
