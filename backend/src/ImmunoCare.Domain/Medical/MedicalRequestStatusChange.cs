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

    public string? Note { get; set; }
}
