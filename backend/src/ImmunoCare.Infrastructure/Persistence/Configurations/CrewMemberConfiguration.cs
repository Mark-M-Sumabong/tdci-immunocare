using ImmunoCare.Domain.Crew;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class CrewMemberConfiguration : IEntityTypeConfiguration<CrewMember>
{
    public void Configure(EntityTypeBuilder<CrewMember> builder)
    {
        // (ClientId, Id) lets dependent rows reference crew of their own client only.
        builder.HasAlternateKey(c => new { c.ClientId, c.Id });
        builder.Property(c => c.EmployeeNumber).HasMaxLength(20);
        builder.HasIndex(c => new { c.ClientId, c.EmployeeNumber }).IsUnique();
        builder.Property(c => c.FamilyName).HasMaxLength(100);
        builder.Property(c => c.GivenName).HasMaxLength(100);
        builder.Property(c => c.Position).HasMaxLength(100);
        builder.HasIndex(c => new { c.ClientId, c.IsActive, c.Readiness });
    }
}
