using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// One status transition of a medical request (table <c>MedicalRequestStatusHistory</c>, section 14.11). Written by
/// <see cref="MedicalRequest"/> on every transition, in the same save. Append-only: the database refuses updates and
/// deletes of this table. Like every business table it has the standard audit fields and is in the change history.
/// </summary>
public sealed class MedicalRequestStatusChange : AuditableEntity, IClientOwned
{
    public const int NoteMaxLength = 500;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    /// <summary>The status before; null only for a first status that had none before it (not used yet).</summary>
    public MedicalRequestStage? FromStatus { get; set; }

    public MedicalRequestStage ToStatus { get; set; }

    public DateTimeOffset ChangedAt { get; set; }

    /// <summary>The user who made the change; null for the system.</summary>
    public int? ChangedBy { get; set; }

    /// <summary>The note, or for a rejection its reason (at most <see cref="NoteMaxLength"/> characters).</summary>
    public string? Note { get; set; }

    /// <summary>
    /// The <c>Idempotency-Key</c> of the request that made a decision (approve, reject, and later transitions), unique
    /// per client and request when set: a retry with the same key finds this row and gets the same answer.
    /// Null for submission (its key is on the request) and for older rows.
    /// </summary>
    public Guid? IdempotencyKey { get; set; }
}
