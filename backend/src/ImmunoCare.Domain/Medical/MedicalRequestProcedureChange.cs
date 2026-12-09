using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// One change of a procedure's status at the Medical Examination stage (table <c>MedicalRequestProcedureChanges</c>,
/// M4): the old and the new status, why, and who. Written by <see cref="MedicalRequest.UpdateProgress"/> in the same
/// save, so corrections keep what was recorded before.
/// </summary>
public sealed class MedicalRequestProcedureChange : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public int MedicalRequestProcedureId { get; set; }

    public ProcedureStatus FromStatus { get; set; }

    public ProcedureStatus ToStatus { get; set; }

    /// <summary>For a change to Completed: when the clinic finished it.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>For a change to Waived: a <see cref="WaiveReason.Code"/> of the client.</summary>
    public string? ReasonCode { get; set; }

    public int ChangedBy { get; set; }

    public DateTimeOffset ChangedAt { get; set; }

    /// <summary>
    /// The <c>Idempotency-Key</c> of the Update Progress that made it. One update can change several procedures, so the
    /// key repeats across its rows; the request's row lock keeps two updates with one key from both saving.
    /// </summary>
    public Guid? IdempotencyKey { get; set; }
}
