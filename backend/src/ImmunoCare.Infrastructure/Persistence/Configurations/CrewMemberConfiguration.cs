using ImmunoCare.Domain.Crew;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class CrewMemberConfiguration : IEntityTypeConfiguration<CrewMember>
{
    public void Configure(EntityTypeBuilder<CrewMember> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.EmployeeNumber).HasMaxLength(20);
        builder.HasIndex(c => c.EmployeeNumber).IsUnique();
        builder.Property(c => c.FamilyName).HasMaxLength(100);
        builder.Property(c => c.GivenName).HasMaxLength(100);
        builder.Property(c => c.Position).HasMaxLength(100);
        builder.HasIndex(c => new { c.IsActive, c.Readiness });
    }
}
