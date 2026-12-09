using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// One procedure of a request (table <c>MedicalRequestProcedures</c>, S4): copied from the package's inclusions when
/// the clinic's schedule is confirmed, so later package changes don't alter the request. Holds the procedure's name
/// and status only, never a result. Its progress is recorded at the Medical Examination stage (M4).
/// </summary>
public sealed class MedicalRequestProcedure : AuditableEntity, IClientOwned
{
    public const int NameMaxLength = MedicalPackageInclusion.NameMaxLength;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public required string Name { get; set; }

    public ProcedureKind Kind { get; set; }

    /// <summary>Done only when required ("if required").</summary>
    public bool IsConditional { get; set; }

    public int SortOrder { get; set; }

    public ProcedureStatus Status { get; set; }

    public DateTimeOffset StatusChangedAt { get; set; }

    /// <summary>Who set the status; null for the system.</summary>
    public int? StatusChangedBy { get; set; }

    /// <summary>When the clinic finished it; set only while <see cref="Status"/> is Completed (M4).</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>A <see cref="WaiveReason.Code"/> of the client; set only while <see cref="Status"/> is Waived (M4).</summary>
    public string? WaiveReasonCode { get; set; }
}

/// <summary>A package inclusion as it is copied onto a request.</summary>
public sealed record ProcedureTemplate(string Name, ProcedureKind Kind, bool IsConditional, int SortOrder);
