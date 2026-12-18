using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

// The process definition behind the Process Tracking tab (medical-request-process-tracking.md, D1): per client and
// purpose, versioned, and snapshotted onto each request at submission so later changes don't move its targets.

/// <summary>
/// A client's process for a purpose (table <c>ProcessDefinitions</c>): the six steps' names, owners, targets and texts.
/// A null <see cref="PurposeId"/> is the client's default, used for any purpose without its own. A change is a new
/// version; at most one version per client and purpose is active.
/// </summary>
public sealed class ProcessDefinition : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    /// <summary>The purpose; null for the client's default definition.</summary>
    public int? PurposeId { get; set; }

    public MedicalRequestPurpose? Purpose { get; set; }

    /// <summary>1 for the first; a change adds the next version and deactivates the one before.</summary>
    public int Version { get; set; }

    public bool IsActive { get; set; }

    /// <summary>Seeded values the business hasn't confirmed yet (D1).</summary>
    public bool NeedsBusinessReview { get; set; }

    public List<ProcessDefinitionStep> Steps { get; set; } = [];
}

/// <summary>One step of a <see cref="ProcessDefinition"/> (table <c>ProcessDefinitionSteps</c>). Its key is one of the six milestones.</summary>
public sealed class ProcessDefinitionStep : AuditableEntity, IClientOwned
{
    public const int KeyMaxLength = 40;
    public const int NameMaxLength = 60;
    public const int ResponsibleRoleMaxLength = 80;
    public const int DescriptionMaxLength = 300;
    public const int StartsWhenMaxLength = 200;

    /// <summary>Targets are 0 to this many working days, in halves.</summary>
    public const decimal MaxTargetWorkingDays = 30m;

    public int ClientId { get; set; }

    public int ProcessDefinitionId { get; set; }

    /// <summary>1 to 6, in the workflow's order.</summary>
    public int SortOrder { get; set; }

    /// <summary>The milestone key, e.g. <c>clinic-scheduled</c>. Never renamed.</summary>
    public required string Key { get; set; }

    public required string Name { get; set; }

    /// <summary>A display label, e.g. "Clinic / Medical Provider"; not a role of the role catalog (D4).</summary>
    public required string ResponsibleRole { get; set; }

    /// <summary>Working days, in halves (<c>numeric(4,1)</c>).</summary>
    public decimal TargetWorkingDays { get; set; }

    public required string Description { get; set; }

    public required string StartsWhen { get; set; }
}

/// <summary>
/// The process definition as it stood when a request was submitted (table <c>MedicalRequestProcessSnapshots</c>, D1):
/// one row per submitted request, written by submission or, for older requests, by the backfill.
/// </summary>
public sealed class MedicalRequestProcessSnapshot : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    /// <summary>The definition it was taken from; null if that definition is gone.</summary>
    public int? ProcessDefinitionId { get; set; }

    public int DefinitionVersion { get; set; }

    /// <summary>The steps as JSON (<c>jsonb</c>): always read whole.</summary>
    public required string Steps { get; set; }

    /// <summary>Taken by the backfill from the definition current then, not at submission.</summary>
    public bool Backfilled { get; set; }
}
