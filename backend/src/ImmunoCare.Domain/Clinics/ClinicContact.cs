using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Clinics;

/// <summary>
/// A person at a clinic the team talks to about requests (table <c>ClinicContacts</c>, medical-request-audit-communication.md,
/// B1 and E7). An external contact with no login: messages from them are recorded by an internal user. A contact no
/// longer at the clinic is made inactive rather than deleted, so earlier threads still name them.
/// </summary>
public sealed class ClinicContact : AuditableEntity, IClientOwned
{
    public const int NameMaxLength = 150;
    public const int TitleMaxLength = 100;

    public int ClientId { get; set; }

    public int ClinicId { get; set; }

    public required string Name { get; set; }

    /// <summary>E.g. "Clinic Coordinator".</summary>
    public string? Title { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public bool IsActive { get; set; } = true;
}
