using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ReferencesCrewMember(a => a.CrewMember, a => new { a.ClientId, a.CrewMemberId });
        builder.ReferencesClinic(a => a.Clinic, a => new { a.ClientId, a.ClinicId });
        builder.HasIndex(a => new { a.ClientId, a.ScheduledAt });
    }
}
