using ImmunoCare.Domain.Readiness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class ReadinessSnapshotConfiguration : IEntityTypeConfiguration<ReadinessSnapshot>
{
    public void Configure(EntityTypeBuilder<ReadinessSnapshot> builder)
    {
        builder.HasIndex(s => new { s.ClientId, s.Month }).IsUnique();
        builder.Property(s => s.CompliancePercent).HasPrecision(5, 2);
        builder.Property(s => s.TargetPercent).HasPrecision(5, 2);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ReadinessSnapshots_MonthStart", "EXTRACT(DAY FROM \"Month\") = 1");
            t.HasCheckConstraint("CK_ReadinessSnapshots_Counts", "\"TotalCrew\" >= 0 AND \"MedicallyReady\" BETWEEN 0 AND \"TotalCrew\"");
            t.HasCheckConstraint("CK_ReadinessSnapshots_Percents", "\"CompliancePercent\" BETWEEN 0 AND 100 AND \"TargetPercent\" BETWEEN 0 AND 100");
        });
    }
}
