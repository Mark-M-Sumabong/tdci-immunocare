using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class MedicalCaseConfiguration : IEntityTypeConfiguration<MedicalCase>
{
    public void Configure(EntityTypeBuilder<MedicalCase> builder)
    {
        builder.ReferencesCrewMember(c => c.CrewMember, c => new { c.ClientId, c.CrewMemberId });
        builder.Property(c => c.Requirement).HasMaxLength(200);
        // Open cases by due date: the dashboard's case list and "due within 7 days".
        builder.HasIndex(c => new { c.ClientId, c.DueDate }).HasFilter("\"ResolvedAt\" IS NULL");
        builder.ToTable(t => t.HasCheckConstraint("CK_MedicalCases_ResolvedAt", "\"ResolvedAt\" IS NULL OR \"ResolvedAt\" >= \"OpenedAt\""));
    }
}
