using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// The process definition and the request's snapshot (medical-request-process-tracking.md, D1). Every reference
// includes ClientId, so the database refuses a link to another client's row.

/// <summary>A client's process for a purpose (null: the client's default), versioned; at most one active version.</summary>
internal sealed class ProcessDefinitionConfiguration : IEntityTypeConfiguration<ProcessDefinition>
{
    public void Configure(EntityTypeBuilder<ProcessDefinition> builder)
    {
        builder.HasOne(d => d.Purpose).WithMany()
            .HasForeignKey(d => new { d.ClientId, d.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasAlternateKey(d => new { d.ClientId, d.Id });

        builder.HasIndex(d => new { d.ClientId, d.PurposeId, d.Version }).IsUnique().AreNullsDistinct(false);
        builder.HasIndex(d => new { d.ClientId, d.PurposeId })
            .IsUnique()
            .AreNullsDistinct(false)
            .HasFilter("\"IsActive\"")
            .HasDatabaseName("IX_ProcessDefinitions_Active");

        builder.ToTable(t => t.HasCheckConstraint("CK_ProcessDefinitions_Version", "\"Version\" >= 1"));
    }
}

/// <summary>A definition's steps: one per milestone key, in order.</summary>
internal sealed class ProcessDefinitionStepConfiguration : IEntityTypeConfiguration<ProcessDefinitionStep>
{
    public void Configure(EntityTypeBuilder<ProcessDefinitionStep> builder)
    {
        builder.HasOne<ProcessDefinition>().WithMany(d => d.Steps)
            .HasForeignKey(s => new { s.ClientId, s.ProcessDefinitionId })
            .HasPrincipalKey(d => new { d.ClientId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => new { s.ClientId, s.ProcessDefinitionId, s.Key }).IsUnique();
        builder.HasIndex(s => new { s.ClientId, s.ProcessDefinitionId, s.SortOrder }).IsUnique();

        builder.Property(s => s.Key).HasMaxLength(ProcessDefinitionStep.KeyMaxLength);
        builder.Property(s => s.Name).HasMaxLength(ProcessDefinitionStep.NameMaxLength);
        builder.Property(s => s.ResponsibleRole).HasMaxLength(ProcessDefinitionStep.ResponsibleRoleMaxLength);
        builder.Property(s => s.Description).HasMaxLength(ProcessDefinitionStep.DescriptionMaxLength);
        builder.Property(s => s.StartsWhen).HasMaxLength(ProcessDefinitionStep.StartsWhenMaxLength);
        builder.Property(s => s.TargetWorkingDays).HasPrecision(4, 1);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ProcessDefinitionSteps_SortOrder", "\"SortOrder\" BETWEEN 1 AND 6");
            t.HasCheckConstraint(
                "CK_ProcessDefinitionSteps_Target",
                "\"TargetWorkingDays\" >= 0 AND \"TargetWorkingDays\" <= 30 AND \"TargetWorkingDays\" * 2 = trunc(\"TargetWorkingDays\" * 2)");
        });
    }
}

/// <summary>The request's snapshot (D1): one row per submitted request, its steps as jsonb.</summary>
internal sealed class MedicalRequestProcessSnapshotConfiguration : IEntityTypeConfiguration<MedicalRequestProcessSnapshot>
{
    public void Configure(EntityTypeBuilder<MedicalRequestProcessSnapshot> builder)
    {
        builder.HasOne<MedicalRequest>().WithMany()
            .HasForeignKey(s => new { s.ClientId, s.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // The definition may be replaced later; the snapshot keeps its steps either way.
        builder.HasOne<ProcessDefinition>().WithMany()
            .HasForeignKey(s => new { s.ClientId, s.ProcessDefinitionId })
            .HasPrincipalKey(d => new { d.ClientId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(s => new { s.ClientId, s.MedicalRequestId }).IsUnique();
        builder.Property(s => s.Steps).HasColumnType("jsonb");
    }
}
