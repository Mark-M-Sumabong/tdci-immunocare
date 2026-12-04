using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Crew;

namespace ImmunoCare.Domain.Medical;

/// <summary>A dated medical document; valid from <see cref="IssuedOn"/> until <see cref="ExpiresOn"/>.</summary>
public sealed class MedicalCertificate : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    public CrewMember CrewMember { get; set; } = null!;

    public CertificateType Type { get; set; }

    public DateOnly IssuedOn { get; set; }

    public DateOnly ExpiresOn { get; set; }

    public bool IsValidOn(DateOnly date) => IssuedOn <= date && date <= ExpiresOn;
}
