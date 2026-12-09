using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// Why a required procedure wasn't done (M4), a client lookup. Codes are stored and never change; names may. No free
/// text goes with it, so no medical details can be typed in.
/// </summary>
public sealed class WaiveReason : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    /// <summary>For example <c>clinic-unable</c>: lower-case letters, digits and hyphens.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}
