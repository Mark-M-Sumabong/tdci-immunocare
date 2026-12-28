using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Approvals;

/// <summary>Which list a <see cref="ChangeReason"/> belongs to.</summary>
public enum ChangeReasonSet
{
    /// <summary>Why a request's details are edited after submission (Part B).</summary>
    Edit,

    /// <summary>Why a request is escalated (decision 11).</summary>
    Escalation,

    /// <summary>Why an approver rejects a change request's step.</summary>
    Rejection,

    /// <summary>Why a cancelled request is reopened (decision 16).</summary>
    Reopen,

    /// <summary>What needs clarification before a new request is decided (Part 3, decision 9).</summary>
    Clarification,
}

/// <summary>
/// A reason code for request actions, a client lookup like <c>CancelReason</c> and <c>RescheduleReason</c> (which keep
/// their own tables). Codes are stored and never change; names may. <see cref="OtherCode"/> needs a note.
/// </summary>
public sealed class ChangeReason : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;
    public const string OtherCode = "other";

    public int ClientId { get; set; }

    public ChangeReasonSet Set { get; set; }

    /// <summary>Lower-case letters, digits and hyphens.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>A file attached to a change request: one of the request's own attachments, stage <c>change-request</c>.</summary>
public sealed class ChangeRequestAttachment : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    /// <summary>The change request's request: the database refuses a file of another request.</summary>
    public int MedicalRequestId { get; set; }

    public int ChangeRequestId { get; set; }

    public int AttachmentId { get; set; }
}
