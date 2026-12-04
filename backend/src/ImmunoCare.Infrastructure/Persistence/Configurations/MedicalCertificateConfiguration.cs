using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class MedicalCertificateConfiguration : IEntityTypeConfiguration<MedicalCertificate>
{
    public void Configure(EntityTypeBuilder<MedicalCertificate> builder)
    {
        builder.ReferencesCrewMember(c => c.CrewMember, c => new { c.ClientId, c.CrewMemberId });
        builder.HasIndex(c => new { c.ClientId, c.Type, c.ExpiresOn });
        builder.ToTable(t => t.HasCheckConstraint("CK_MedicalCertificates_Dates", "\"ExpiresOn\" >= \"IssuedOn\""));
    }
}
