using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Clinics;

/// <summary>A clinic or medical center the client has accredited for crew examinations.</summary>
public sealed class Clinic : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    /// <summary>Unique within the client.</summary>
    public required string Name { get; set; }

    public required string City { get; set; }
}
