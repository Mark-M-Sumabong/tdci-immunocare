using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Crew;

namespace ImmunoCare.Domain.Medical;

/// <summary>A request for a medical exam or clearance, tracked from request to completion.</summary>
public sealed class MedicalRequest : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    public CrewMember CrewMember { get; set; } = null!;

    public MedicalRequestType Type { get; set; }

    public MedicalRequestStage Stage { get; set; }

    /// <summary>Clinic handling the request, once scheduled.</summary>
    public int? ClinicId { get; set; }

    public Clinic? Clinic { get; set; }

    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>When the crew member was cleared; set only when <see cref="Stage"/> is Completed.</summary>
    public DateTimeOffset? CompletedAt { get; set; }
}
