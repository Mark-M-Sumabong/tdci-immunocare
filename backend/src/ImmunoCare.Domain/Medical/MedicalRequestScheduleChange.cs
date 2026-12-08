using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// One reschedule of a confirmed appointment (table <c>MedicalRequestScheduleChanges</c>, S5): the old and the new
/// slot, why, and who. Written by <see cref="MedicalRequest.Reschedule"/> in the same save.
/// </summary>
public sealed class MedicalRequestScheduleChange : AuditableEntity, IClientOwned
{
    public const int NoteMaxLength = 500;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public int FromClinicId { get; set; }

    public DateOnly FromDate { get; set; }

    public TimeOnly FromStartTime { get; set; }

    public required string FromTimeZoneId { get; set; }

    public int ToClinicId { get; set; }

    public DateOnly ToDate { get; set; }

    public TimeOnly ToStartTime { get; set; }

    public required string ToTimeZoneId { get; set; }

    /// <summary>A <see cref="RescheduleReason.Code"/> of the client.</summary>
    public required string ReasonCode { get; set; }

    /// <summary>Optional; never medical details. Not sent in the outbox.</summary>
    public string? Note { get; set; }

    public int ChangedBy { get; set; }

    public DateTimeOffset ChangedAt { get; set; }

    /// <summary>The <c>Idempotency-Key</c> of the reschedule, unique per client and request: a retry gets the same answer.</summary>
    public Guid? IdempotencyKey { get; set; }
}
