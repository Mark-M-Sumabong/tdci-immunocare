using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class MedicalCertificateConfiguration : IEntityTypeConfiguration<MedicalCertificate>
{
    public void Configure(EntityTypeBuilder<MedicalCertificate> builder)
    {
        builder.HasKey(c => c.Id);
        builder.HasOne(c => c.CrewMember).WithMany().HasForeignKey(c => c.CrewMemberId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.CrewMemberId, c.Type });
        builder.ToTable(t => t.HasCheckConstraint("ck_medical_certificates_dates", "expires_on >= issued_on"));
    }
}
