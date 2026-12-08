using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// A procedure or package (Step 2, "Select Procedure / Package"), e.g. "Standard PEME Package – Seafarer". It covers
/// one or more service types and lists what it includes.
/// </summary>
public sealed class MedicalPackage : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 150;
    public const int DescriptionMaxLength = 500;

    public int ClientId { get; set; }

    /// <summary>Stable identifier, unique within the client, e.g. "PEME-SEAFARER-STD".</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>The only purpose the package may be used for; null for any purpose.</summary>
    public int? PurposeId { get; set; }

    public int SortOrder { get; set; }

    public const int MinTurnaroundWorkingDays = 1;
    public const int MaxTurnaroundWorkingDays = 30;

    /// <summary>
    /// Typical working days (Monday–Friday) from the appointment until results are ready; null when unknown. Step 3
    /// warns when the appointment plus this falls after the target completion date.
    /// </summary>
    public int? TypicalTurnaroundWorkingDays { get; set; }

    /// <summary>Inactive packages are no longer offered; requests that already have one keep it.</summary>
    public bool IsActive { get; set; } = true;

    public List<MedicalPackageServiceType> ServiceTypes { get; set; } = [];

    public List<MedicalPackageInclusion> Inclusions { get; set; } = [];

    /// <summary>
    /// Whether the package may be chosen for a request with this purpose and these services: it is active, it is
    /// for any purpose or this one, and every service type it covers is among the selected ones.
    /// </summary>
    public static bool IsValidFor(bool isActive, int? packagePurposeId, IReadOnlyCollection<int> packageServiceTypeIds,
        int requestPurposeId, IReadOnlyCollection<int> selectedServiceTypeIds) =>
        isActive
        && (packagePurposeId is null || packagePurposeId == requestPurposeId)
        && packageServiceTypeIds.Count > 0
        && packageServiceTypeIds.All(selectedServiceTypeIds.Contains);
}

/// <summary>A service type a package covers.</summary>
public sealed class MedicalPackageServiceType : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int PackageId { get; set; }

    public int ServiceTypeId { get; set; }
}

/// <summary>One line of "Package Inclusions", e.g. "Chest X-ray".</summary>
public sealed class MedicalPackageInclusion : AuditableEntity, IClientOwned
{
    public const int NameMaxLength = 200;

    public int ClientId { get; set; }

    public int PackageId { get; set; }

    public required string Name { get; set; }

    /// <summary>Done only when required ("if required"), e.g. a drug and alcohol test.</summary>
    public bool IsConditional { get; set; }

    public int SortOrder { get; set; }

    /// <summary>What the inclusion is (S4); a <see cref="ProcedureKind.Deliverable"/> isn't copied onto requests.</summary>
    public ProcedureKind Kind { get; set; } = ProcedureKind.Examination;
}
