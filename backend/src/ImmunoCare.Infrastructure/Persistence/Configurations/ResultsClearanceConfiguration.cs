using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// The Results & Clearance stage (medical-request-detail.md, section 12). The request's and the procedures' new
// columns are configured with them (MedicalRequestConfiguration, MedicalRequestProcedureConfiguration).

/// <summary>The result codes per procedure kind (R4), a client lookup.</summary>
internal sealed class ResultCodeConfiguration : IEntityTypeConfiguration<ResultCode>
{
    public void Configure(EntityTypeBuilder<ResultCode> builder)
    {
        builder.Property(c => c.Code).HasMaxLength(ResultCode.CodeMaxLength);
        builder.Property(c => c.Name).HasMaxLength(ResultCode.NameMaxLength);
        builder.HasIndex(c => new { c.ClientId, c.Kind, c.Code }).IsUnique();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ResultCodes_Code", "\"Code\" ~ '^[a-z0-9-]+$'");
            // The evaluation's code is the medical result (R4); a deliverable isn't a test.
            t.HasCheckConstraint("CK_ResultCodes_Kind", "\"Kind\" NOT IN ('Evaluation', 'Deliverable')");
        });
    }
}

/// <summary>The validity rules (R5): one per purpose, and one without a purpose as the client's default.</summary>
internal sealed class ClearanceValidityRuleConfiguration : IEntityTypeConfiguration<ClearanceValidityRule>
{
    public void Configure(EntityTypeBuilder<ClearanceValidityRule> builder)
    {
        builder.HasOne<MedicalRequestPurpose>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.ClientId, r.PurposeId }).IsUnique()
            .HasFilter("\"PurposeId\" IS NOT NULL")
            .HasDatabaseName("IX_ClearanceValidityRules_Purpose");
        builder.HasIndex(r => r.ClientId).IsUnique()
            .HasFilter("\"PurposeId\" IS NULL")
            .HasDatabaseName("IX_ClearanceValidityRules_ClientDefault");
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_ClearanceValidityRules_Months",
            $"\"DefaultMonths\" BETWEEN {ClearanceValidityRule.MinMonths} AND \"MaxMonths\" "
            + $"AND \"MaxMonths\" <= {ClearanceValidityRule.MaxMonthsLimit}"));
    }
}

/// <summary>Why recorded results were corrected (R7), a client lookup.</summary>
internal sealed class ResultCorrectionReasonConfiguration : IEntityTypeConfiguration<ResultCorrectionReason>
{
    public void Configure(EntityTypeBuilder<ResultCorrectionReason> builder)
    {
        builder.Property(r => r.Code).HasMaxLength(ResultCorrectionReason.CodeMaxLength);
        builder.Property(r => r.Name).HasMaxLength(ResultCorrectionReason.NameMaxLength);
        builder.HasIndex(r => new { r.ClientId, r.Code }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_ResultCorrectionReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'"));
    }
}

/// <summary>
/// The results' history (R7): one snapshot per recording or correction, append-only (the trigger is in the
/// ResultsClearanceData migration). The restriction summary is health data: TODO(field-encryption) (R13).
/// </summary>
internal sealed class MedicalRequestResultChangeConfiguration : IEntityTypeConfiguration<MedicalRequestResultChange>
{
    public void Configure(EntityTypeBuilder<MedicalRequestResultChange> builder)
    {
        builder.ToTable("MedicalRequestResultChanges");
        builder.Property(c => c.ReasonCode).HasMaxLength(ResultCorrectionReason.CodeMaxLength);
        builder.Property(c => c.RestrictionSummary).HasMaxLength(ClearanceRules.RestrictionSummaryMaxLength);
        builder.Property(c => c.ProcedureResults).HasColumnType("jsonb");
        builder.Property(c => c.DocumentIds).HasColumnType("jsonb");
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.ChangedAt });

        // One snapshot per command: a reused key can't save a second one.
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("IX_MedicalRequestResultChanges_IdempotencyKey");
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequestResultChanges_Reason", "\"IsCorrection\" = (\"ReasonCode\" IS NOT NULL)");
            t.HasCheckConstraint("CK_MedicalRequestResultChanges_Clearance", ClearanceSql.Consistent);
        });
    }
}

/// <summary>The final documents linked to the results (R12): attachments of the same request, each once.</summary>
internal sealed class MedicalRequestResultDocumentConfiguration : IEntityTypeConfiguration<MedicalRequestResultDocument>
{
    public void Configure(EntityTypeBuilder<MedicalRequestResultDocument> builder)
    {
        builder.ToTable("MedicalRequestResultDocuments");

        // The key includes the request, so a link can only point at the request's own attachment.
        builder.HasOne<MedicalRequestAttachment>().WithMany()
            .HasForeignKey(d => new { d.ClientId, d.MedicalRequestId, d.MedicalRequestAttachmentId })
            .HasPrincipalKey(a => new { a.ClientId, a.MedicalRequestId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => new { d.ClientId, d.MedicalRequestId, d.MedicalRequestAttachmentId }).IsUnique();
    }
}

/// <summary>The R4 and R5 rules as SQL, shared by the request's and the history's check constraints.</summary>
internal static class ClearanceSql
{
    /// <summary>
    /// The result-clearance matrix, the restriction summary only with Fit with Restrictions, and Valid Until only
    /// with Cleared or Conditionally Cleared (the same as <see cref="ClearanceRules"/>).
    /// </summary>
    public const string Consistent =
        "(\"MedicalResult\" IS NULL OR ("
        + "(\"MedicalResult\" = 'FitToWork' AND \"Clearance\" = 'Cleared') "
        + "OR (\"MedicalResult\" = 'FitWithRestrictions' AND \"Clearance\" IN ('ConditionallyCleared', 'NotCleared')) "
        + "OR (\"MedicalResult\" = 'Unfit' AND \"Clearance\" = 'NotCleared') "
        + "OR (\"MedicalResult\" = 'PendingFurtherEvaluation' AND \"Clearance\" = 'Pending'))) "
        + "AND (\"MedicalResult\" IS NULL OR (\"MedicalResult\" = 'FitWithRestrictions') = (\"RestrictionSummary\" IS NOT NULL)) "
        + "AND (\"Clearance\" IS NULL OR (\"Clearance\" IN ('Cleared', 'ConditionallyCleared')) = (\"ClearanceValidUntil\" IS NOT NULL))";
}
