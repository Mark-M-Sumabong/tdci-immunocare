using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class MedicalRequestConfiguration : IEntityTypeConfiguration<MedicalRequest>
{
    public void Configure(EntityTypeBuilder<MedicalRequest> builder)
    {
        builder.HasKey(r => r.Id);
        builder.HasOne(r => r.CrewMember).WithMany().HasForeignKey(r => r.CrewMemberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.Clinic).WithMany().HasForeignKey(r => r.ClinicId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.RequestedAt);
        builder.HasIndex(r => new { r.Stage, r.CompletedAt });
        builder.ToTable(t => t.HasCheckConstraint(
            "ck_medical_requests_completed_at",
            "(stage = 'Completed') = (completed_at IS NOT NULL)"));
    }
}
