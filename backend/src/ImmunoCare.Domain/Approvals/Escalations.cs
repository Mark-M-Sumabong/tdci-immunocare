using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Approvals;

// Escalations (medical-request-actions.md, Part 2, decisions 10 and 11): the matrix of levels, and what happened to each
// escalation. The escalation itself is a ChangeRequest of kind Escalation.

public enum EscalationPriority
{
    Normal,
    High,
    Critical,
}

/// <summary>One level of a client's escalation matrix (table <c>EscalationLevels</c>).</summary>
public sealed class EscalationLevel : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    /// <summary>1 is the first; an escalation only moves up. Unique per client.</summary>
    public int Level { get; set; }

    public ApproverKind RecipientKind { get; set; }

    public string? RecipientRoleCode { get; set; }

    public int? RecipientUserId { get; set; }

    /// <summary>The roles told as well: they can read the request, not act on the escalation.</summary>
    public string[] CcRoleCodes { get; set; } = [];

    /// <summary>Working hours (08:00 to 17:00, client time) to answer in.</summary>
    public int ResponseWorkingHours { get; set; }

    /// <summary>Also writes an <c>EscalationOpened</c> outbox message, for someone outside the app. Off in the seed.</summary>
    public bool SendsOutboxEvent { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Seeded values a business owner hasn't confirmed yet.</summary>
    public bool NeedsBusinessReview { get; set; }
}

public enum EscalationEventKind
{
    Opened,
    Acknowledged,
    NoteAdded,

    /// <summary>Moved up to <see cref="EscalationEvent.Level"/>, with new recipients and a new deadline.</summary>
    EscalatedFurther,
    Resolved,
    Withdrawn,

    /// <summary>The request closed while the escalation was open.</summary>
    Closed,
}

/// <summary>
/// One thing that happened to an escalation (table <c>EscalationEvents</c>, append-only). Opening it and moving it up
/// copy the level's recipients and work out the deadline, so a later change to the matrix doesn't move an open one.
/// </summary>
public sealed class EscalationEvent : AuditableEntity, IClientOwned
{
    public const int TextMaxLength = 500;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public int ChangeRequestId { get; set; }

    public EscalationEventKind Kind { get; set; }

    /// <summary>The escalation's level after this event.</summary>
    public int Level { get; set; }

    /// <summary>A note, or the resolution's summary. Never logged, journalled or sent.</summary>
    public string? Text { get; set; }

    public ApproverKind? RecipientKind { get; set; }

    public string? RecipientRoleCode { get; set; }

    public int? RecipientUserId { get; set; }

    /// <summary>Set, maybe empty, exactly when the event assigns a level.</summary>
    public string[]? CcRoleCodes { get; set; }

    /// <summary>When the assigned level must have answered by.</summary>
    public DateTimeOffset? DueAt { get; set; }

    public int ActedBy { get; set; }

    public DateTimeOffset ActedAt { get; set; }

    /// <summary>The command's <c>Idempotency-Key</c>, unique per client; null when the event came with another command.</summary>
    public Guid? IdempotencyKey { get; set; }

    /// <summary>Whether this event gave the escalation to a level.</summary>
    public bool Assigns => Kind is EscalationEventKind.Opened or EscalationEventKind.EscalatedFurther;

    public static EscalationEvent Of(
        ChangeRequest escalation, EscalationEventKind kind, int by, DateTimeOffset at, string? text = null, Guid? key = null) =>
        new()
        {
            ClientId = escalation.ClientId,
            MedicalRequestId = escalation.MedicalRequestId,
            ChangeRequestId = escalation.Id,
            Kind = kind,
            Level = escalation.EscalationLevel ?? throw new InvalidOperationException("The escalation has no level yet."),
            Text = text,
            ActedBy = by,
            ActedAt = at,
            IdempotencyKey = key,
        };

    /// <summary>The event that gives the escalation, already at <paramref name="level"/>, to that level's recipients.</summary>
    public static EscalationEvent Assign(
        ChangeRequest escalation, EscalationEventKind kind, EscalationLevel level, DateTimeOffset dueAt, int by, DateTimeOffset at, string? text = null, Guid? key = null)
    {
        var assigned = Of(escalation, kind, by, at, text, key);
        if (!assigned.Assigns || assigned.Level != level.Level)
        {
            throw new InvalidOperationException("Only opening or moving up assigns the escalation's own level.");
        }

        assigned.RecipientKind = level.RecipientKind;
        assigned.RecipientRoleCode = level.RecipientRoleCode;
        assigned.RecipientUserId = level.RecipientUserId;
        assigned.CcRoleCodes = [.. level.CcRoleCodes];
        assigned.DueAt = dueAt;
        return assigned;
    }
}
