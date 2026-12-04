using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Crew;

namespace ImmunoCare.Domain.Medical;

/// <summary>One crew member's booked clinic visit.</summary>
public sealed class Appointment
{
    public Guid Id { get; set; }

    public Guid CrewMemberId { get; set; }

    public CrewMember CrewMember { get; set; } = null!;

    public Guid ClinicId { get; set; }

    public Clinic Clinic { get; set; } = null!;

    public AppointmentType Type { get; set; }

    public DateTimeOffset ScheduledAt { get; set; }
}
