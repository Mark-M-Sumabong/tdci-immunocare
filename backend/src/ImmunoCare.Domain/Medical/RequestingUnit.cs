using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>The department or team a medical request is raised for ("Requested By"), e.g. "HR – Manning &amp; Deployment".</summary>
public sealed class RequestingUnit : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    /// <summary>Stable identifier, unique within the client, e.g. "HR-MANNING".</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Inactive units can no longer be chosen; requests that already use one keep it.</summary>
    public bool IsActive { get; set; } = true;
}
