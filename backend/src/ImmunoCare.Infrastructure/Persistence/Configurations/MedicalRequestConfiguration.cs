using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class MedicalRequestConfiguration : IEntityTypeConfiguration<MedicalRequest>
{
    public void Configure(EntityTypeBuilder<MedicalRequest> builder)
    {
        builder.ReferencesCrewMember(r => r.CrewMember, r => new { r.ClientId, r.CrewMemberId });
        // ClinicId is optional: PostgreSQL skips the check while it is null.
        builder.ReferencesClinic(r => r.Clinic, r => new { r.ClientId, r.ClinicId });
        builder.HasIndex(r => new { r.ClientId, r.Stage });
        builder.HasIndex(r => new { r.ClientId, r.RequestedAt });
        builder.HasIndex(r => new { r.ClientId, r.CompletedAt });
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequests_CompletedAt", "(\"Stage\" = 'Completed') = (\"CompletedAt\" IS NOT NULL)");
            t.HasCheckConstraint("CK_MedicalRequests_CompletedAfterRequested", "\"CompletedAt\" IS NULL OR \"CompletedAt\" >= \"RequestedAt\"");
        });
    }
}
