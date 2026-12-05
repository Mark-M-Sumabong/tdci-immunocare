using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// A medical service a request can include (Step 2, "Select Medical Service(s)"), e.g. PEME or Vaccination. The
/// standard service types use the same codes as the standard purposes, so a purpose can preselect its service.
/// </summary>
public sealed class MedicalServiceType : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 200;

    public int ClientId { get; set; }

    /// <summary>Stable identifier, unique within the client, e.g. "PEME".</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>True for "Other Medical (Specify)": choosing it needs a description.</summary>
    public bool RequiresOtherText { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Inactive service types can no longer be chosen; requests that already have one keep it.</summary>
    public bool IsActive { get; set; } = true;
}
