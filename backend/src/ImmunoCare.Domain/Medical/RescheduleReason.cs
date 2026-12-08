using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>Why an appointment was moved (S5), a client lookup. Codes are stored and never change; names may.</summary>
public sealed class RescheduleReason : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    /// <summary>For example <c>crew-unavailable</c>: lower-case letters, digits and hyphens.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}
