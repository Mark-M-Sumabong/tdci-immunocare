using ImmunoCare.Domain.Readiness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class ReadinessSnapshotConfiguration : IEntityTypeConfiguration<ReadinessSnapshot>
{
    public void Configure(EntityTypeBuilder<ReadinessSnapshot> builder)
    {
        builder.HasKey(s => s.Month);
        builder.Property(s => s.CompliancePercent).HasPrecision(5, 2);
        builder.Property(s => s.TargetPercent).HasPrecision(5, 2);
        builder.ToTable(t => t.HasCheckConstraint("ck_readiness_snapshots_month_start", "EXTRACT(DAY FROM month) = 1"));
    }
}
