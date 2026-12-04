using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Crew;

namespace ImmunoCare.Domain.Medical;

/// <summary>One crew member's booked clinic visit.</summary>
public sealed class Appointment : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    public CrewMember CrewMember { get; set; } = null!;

    public int ClinicId { get; set; }

    public Clinic Clinic { get; set; } = null!;

    public AppointmentType Type { get; set; }

    public DateTimeOffset ScheduledAt { get; set; }
}
