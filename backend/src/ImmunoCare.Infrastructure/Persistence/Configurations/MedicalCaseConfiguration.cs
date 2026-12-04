using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class MedicalCaseConfiguration : IEntityTypeConfiguration<MedicalCase>
{
    public void Configure(EntityTypeBuilder<MedicalCase> builder)
    {
        builder.HasKey(c => c.Id);
        builder.HasOne(c => c.CrewMember).WithMany().HasForeignKey(c => c.CrewMemberId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(c => c.Requirement).HasMaxLength(200);
        builder.HasIndex(c => new { c.ResolvedAt, c.DueDate });
    }
}
