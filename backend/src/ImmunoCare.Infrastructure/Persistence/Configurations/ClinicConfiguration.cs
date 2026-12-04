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
    }
}
