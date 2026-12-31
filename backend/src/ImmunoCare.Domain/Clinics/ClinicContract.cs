using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Clinics;

/// <summary>
/// The company's contract with a clinic (docs/architecture/clinic-management.md, section 3.5). A renewal is a new
/// contract, and those of one clinic never overlap: writers check it (<c>ClinicContractRules</c>), because an exclusion
/// constraint would need the btree_gist extension. Its file isn't kept here.
/// </summary>
public sealed class ClinicContract : AuditableEntity, IClientOwned
{
    public const int ReferenceMaxLength = 60;
    public const int NotesMaxLength = 500;
    public const int EndReasonMaxLength = 300;

    public int ClientId { get; set; }

    public int ClinicId { get; set; }

    /// <summary>The company's own reference, unique within the clinic.</summary>
    public required string Reference { get; set; }

    public DateOnly StartsOn { get; set; }

    /// <summary>The last day, as signed.</summary>
    public DateOnly EndsOn { get; set; }

    public string? Notes { get; set; }

    /// <summary>
    /// The last day when it was ended early, before <see cref="EndsOn"/>. The day before <see cref="StartsOn"/> for a
    /// contract that was called off before it began.
    /// </summary>
    public DateOnly? EndedOn { get; set; }

    /// <summary>Set together with <see cref="EndedOn"/>.</summary>
    public string? EndReason { get; set; }

    /// <summary>The last day it is in force.</summary>
    public DateOnly LastDay => EndedOn ?? EndsOn;

    /// <summary>Called off before it began.</summary>
    public bool NeverBegan => EndedOn < StartsOn;

    public bool IsInForceOn(DateOnly date) => StartsOn <= date && date <= LastDay;
}

/// <summary>
/// One change of a clinic's two switches, with its reason (clinic-management.md, section 3.1). Who and when are the row's
/// own <see cref="AuditableEntity.CreatedBy"/> and <see cref="AuditableEntity.CreatedAt"/>. Only added, never changed.
/// </summary>
public sealed class ClinicStatusChange : AuditableEntity, IClientOwned
{
    public const int ReasonMaxLength = 300;

    public int ClientId { get; set; }

    public int ClinicId { get; set; }

    public bool WasActive { get; set; }

    public bool WasAccredited { get; set; }

    public bool IsActive { get; set; }

    public bool IsAccredited { get; set; }

    public required string Reason { get; set; }
}
