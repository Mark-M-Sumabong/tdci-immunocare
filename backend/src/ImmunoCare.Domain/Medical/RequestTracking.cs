using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

// Team Requests (medical-request-tracking.md): who is in which team, who is responsible for a request, the reminders sent
// to its crew member, and the requests it is linked to.

/// <summary>A user's membership of a requesting unit: the team of decision 1 (table <c>RequestingUnitMembers</c>).</summary>
public sealed class RequestingUnitMember : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int RequestingUnitId { get; set; }

    public int UserId { get; set; }
}

/// <summary>
/// One person's time as a request's responsible person (decision 2, table <c>MedicalRequestAssignments</c>). A request has
/// at most one open row; ended rows are its history.
/// </summary>
public sealed class MedicalRequestAssignment : AuditableEntity, IClientOwned
{
    public const int NoteMaxLength = 500;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public int AssigneeUserId { get; set; }

    public int AssignedBy { get; set; }

    public DateTimeOffset AssignedAt { get; set; }

    /// <summary>Optional, no medical details. Never in the audit text, the notification or a log.</summary>
    public string? Note { get; set; }

    /// <summary>Null while they are responsible.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    public int? EndedBy { get; set; }

    /// <summary>The <c>Idempotency-Key</c> of the command that made the assignment.</summary>
    public Guid IdempotencyKey { get; set; }

    /// <summary>The key of the command that ended it: unassigning adds no row, so its retry is found here.</summary>
    public Guid? EndedIdempotencyKey { get; set; }

    public bool IsOpen => EndedAt is null;

    public void End(int by, DateTimeOffset at, Guid key)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("The assignment has already ended.");
        }

        EndedAt = at;
        EndedBy = by;
        EndedIdempotencyKey = key;
    }
}

/// <summary>What a reminder to the crew member is about (decision 8). Fixed texts, nothing clinical.</summary>
public enum CrewReminderTemplate
{
    /// <summary>The confirmed appointment.</summary>
    Appointment,

    /// <summary>A request document is missing or was rejected.</summary>
    Documents,

    /// <summary>Please get in touch.</summary>
    ContactUs,
}

/// <summary>A reminder queued for a request's crew member (table <c>MedicalRequestCrewReminders</c>); its text is the message.</summary>
public sealed class MedicalRequestCrewReminder : AuditableEntity, IClientOwned
{
    public const int NoteMaxLength = 500;

    /// <summary>One reminder per request in this time, whoever sends it.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public CrewReminderTemplate Template { get; set; }

    public int MessageId { get; set; }

    public int SentBy { get; set; }

    public DateTimeOffset SentAt { get; set; }

    public Guid IdempotencyKey { get; set; }

    /// <summary>When the next reminder is possible.</summary>
    public DateTimeOffset NextAt => SentAt + Interval;
}

/// <summary>What the first request is to the second one (decision 8).</summary>
public enum RequestLinkType
{
    Related,
    FollowUp,
    Duplicate,
    Replaces,
}

/// <summary>
/// A link between two requests (table <c>MedicalRequestLinks</c>): one row for both directions, so the two sides always
/// agree. <see cref="FromRequestId"/> is the follow-up, the duplicate or the replacement of <see cref="ToRequestId"/>.
/// </summary>
public sealed class MedicalRequestLink : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int FromRequestId { get; set; }

    public int ToRequestId { get; set; }

    public RequestLinkType Type { get; set; }

    public Guid IdempotencyKey { get; set; }

    /// <summary>Set when it was removed; the row is kept.</summary>
    public DateTimeOffset? RemovedAt { get; set; }

    public int? RemovedBy { get; set; }

    public Guid? RemovedIdempotencyKey { get; set; }

    public bool IsActive => RemovedAt is null;

    public bool Involves(int requestId) => FromRequestId == requestId || ToRequestId == requestId;

    public int OtherThan(int requestId) => FromRequestId == requestId ? ToRequestId
        : ToRequestId == requestId ? FromRequestId
        : throw new ArgumentException($"The link doesn't involve request {requestId}.", nameof(requestId));

    public void Remove(int by, DateTimeOffset at, Guid key)
    {
        if (!IsActive)
        {
            throw new InvalidOperationException("The link was already removed.");
        }

        RemovedAt = at;
        RemovedBy = by;
        RemovedIdempotencyKey = key;
    }
}
