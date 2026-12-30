using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Crew;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// A booked clinic visit of the demo data, which nothing reads any more: real bookings are on the
/// <see cref="MedicalRequest"/> itself.
/// </summary>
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
