using ImmunoCare.Domain.Clinics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class ClinicConfiguration : IEntityTypeConfiguration<Clinic>
{
    public void Configure(EntityTypeBuilder<Clinic> builder)
    {
        // (ClientId, Id) lets dependent rows reference clinics of their own client only.
        builder.HasAlternateKey(c => new { c.ClientId, c.Id });
        builder.Property(c => c.Name).HasMaxLength(150);
        builder.HasIndex(c => new { c.ClientId, c.Name }).IsUnique();
        builder.Property(c => c.City).HasMaxLength(100);

        // Step 3 (Clinic & Schedule): the domain has these since Module 1; their columns and tables arrive with the
        // Module 2 migration, which replaces these lines with their mapping.
        builder.Ignore(c => c.Address);
        builder.Ignore(c => c.Phone);
        builder.Ignore(c => c.Email);
        builder.Ignore(c => c.TimeZoneId);
        builder.Ignore(c => c.SlotLengthMinutes);
        builder.Ignore(c => c.CapacityPerSlot);
        builder.Ignore(c => c.IsAccredited);
        builder.Ignore(c => c.IsActive);
        builder.Ignore(c => c.Accreditations);
        builder.Ignore(c => c.ServiceTypes);
        builder.Ignore(c => c.OperatingHours);
        builder.Ignore(c => c.Closures);
    }
}
