using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Deployments;

/// <summary>A ship the client crews, e.g. "MV Ocean Star".</summary>
public sealed class Vessel : AuditableEntity, IClientOwned
{
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    public required string Name { get; set; }

    /// <summary>IMO ship identification number (7 digits), unique within the client when known.</summary>
    public string? ImoNumber { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The flag state, ISO 3166-1 alpha-2 (e.g. <c>PA</c>), for Conditional document requirements (D1); null until
    /// known, which makes a flag-state condition "To Be Confirmed". No screen edits it yet.
    /// </summary>
    public string? FlagState { get; set; }

    public const int FlagStateLength = 2;
}
