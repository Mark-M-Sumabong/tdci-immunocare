namespace ImmunoCare.Domain.Auditing;

/// <summary>
/// One access event: a sign-in, a sign-out, or a read of personal data (e.g. which crew members' records
/// a user saw on the dashboard). Required for sensitive personal information under the Data Privacy Act.
/// Append-only: the database refuses updates and deletes of this table.
/// </summary>
public sealed class AccessLog
{
    public long Id { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>The client the event belongs to; null for a sign-in attempt with an unknown email.</summary>
    public int? ClientId { get; set; }

    /// <summary>The user who acted; null for a sign-in attempt with an unknown email.</summary>
    public int? UserId { get; set; }

    /// <summary>What happened, e.g. "sign-in.succeeded" or "dashboard.viewed".</summary>
    public required string Event { get; set; }

    /// <summary>Kind of record that was seen, e.g. "CrewMember"; null for events without one.</summary>
    public string? SubjectType { get; set; }

    /// <summary>Ids of the records of <see cref="SubjectType"/> that were seen.</summary>
    public int[]? SubjectIds { get; set; }

    /// <summary>Short extra information, e.g. why a sign-in was refused. Never personal data or secrets.</summary>
    public string? Detail { get; set; }

    /// <summary>Network address of the request (IPv4 or IPv6).</summary>
    public string? IpAddress { get; set; }

    public string? TraceId { get; set; }
}
