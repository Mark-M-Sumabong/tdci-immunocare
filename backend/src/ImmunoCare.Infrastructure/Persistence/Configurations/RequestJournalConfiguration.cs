using ImmunoCare.Domain.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

/// <summary>
/// The request journal, request versions and integrity checks (medical-request-audit-communication.md, A1 to A4). Like
/// the other log tables: no foreign keys (entries outlive what they mention and never block a change elsewhere), and
/// append-only (trigger in the migration, rights in <c>DatabaseMigrator</c>).
/// </summary>
internal sealed class MedicalRequestEventConfiguration : IEntityTypeConfiguration<MedicalRequestEvent>
{
    public void Configure(EntityTypeBuilder<MedicalRequestEvent> builder)
    {
        builder.Property(e => e.ActionCode).HasMaxLength(MedicalRequestEvent.ActionCodeMaxLength);
        builder.Property(e => e.Parameters).HasColumnType("jsonb");
        builder.Property(e => e.SearchText).HasMaxLength(MedicalRequestEvent.SearchTextMaxLength);
        builder.Property(e => e.ActorRoles).HasMaxLength(MedicalRequestEvent.ActorRolesMaxLength);
        builder.Property(e => e.SourceKey).HasMaxLength(MedicalRequestEvent.SourceKeyMaxLength);
        builder.Property(e => e.PrevHash).HasMaxLength(32);
        builder.Property(e => e.Hash).HasMaxLength(32);

        // The chain: one row per sequence number per client, and one row per history row.
        builder.HasIndex(e => new { e.ClientId, e.ChainSeq }).IsUnique();
        builder.HasIndex(e => new { e.ClientId, e.SourceKey }).IsUnique().HasFilter("\"SourceKey\" IS NOT NULL");

        // The tab's list, newest first, with and without a category (A6).
        builder.HasIndex(e => new { e.ClientId, e.MedicalRequestId, e.OccurredAt, e.Id }).IsDescending(false, false, true, true);
        builder.HasIndex(e => new { e.ClientId, e.MedicalRequestId, e.Category, e.OccurredAt }).IsDescending(false, false, false, true)
            .HasDatabaseName("IX_MedicalRequestEvents_ClientId_MedicalRequestId_Category");

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequestEvents_ChainSeq", "\"ChainSeq\" >= 1");
            t.HasCheckConstraint("CK_MedicalRequestEvents_Hashes", "octet_length(\"PrevHash\") = 32 AND octet_length(\"Hash\") = 32");
            t.HasCheckConstraint("CK_MedicalRequestEvents_OnBehalfOf", "(\"OnBehalfOfKind\" IS NULL) = (\"OnBehalfOfId\" IS NULL)");
        });
    }
}

internal sealed class MedicalRequestVersionConfiguration : IEntityTypeConfiguration<MedicalRequestVersion>
{
    public void Configure(EntityTypeBuilder<MedicalRequestVersion> builder)
    {
        builder.Property(v => v.ChangeKey).HasMaxLength(MedicalRequestVersion.ChangeKeyMaxLength);
        builder.Property(v => v.Fields).HasMaxLength(MedicalRequestVersion.FieldsMaxLength);
        builder.Property(v => v.SourceKey).HasMaxLength(MedicalRequestEvent.SourceKeyMaxLength);
        builder.HasIndex(v => new { v.ClientId, v.MedicalRequestId, v.Major, v.Minor }).IsUnique();
        builder.HasIndex(v => new { v.ClientId, v.MedicalRequestId, v.SourceKey }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_MedicalRequestVersions_Number", "\"Major\" >= 1 AND \"Minor\" >= 0"));
    }
}

internal sealed class AuditIntegrityCheckConfiguration : IEntityTypeConfiguration<AuditIntegrityCheck>
{
    public void Configure(EntityTypeBuilder<AuditIntegrityCheck> builder)
    {
        builder.Property(c => c.HeadHash).HasMaxLength(32);
        builder.HasIndex(c => new { c.ClientId, c.Id });
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_AuditIntegrityChecks_Failure",
            "(\"Outcome\" = 'Failed') = (\"FailedSeq\" IS NOT NULL AND \"FailureKind\" IS NOT NULL)"));
    }
}
