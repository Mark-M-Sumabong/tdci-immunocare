using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Step 4 (Review & Attach): docs/architecture/medical-request-draft.md, sections 13.5 and 13.9. Every reference
// includes ClientId, so the database itself refuses a link to another client's row.

internal sealed class DocumentTypeConfiguration : IEntityTypeConfiguration<DocumentType>
{
    public void Configure(EntityTypeBuilder<DocumentType> builder)
    {
        builder.HasAlternateKey(t => new { t.ClientId, t.Id });
        builder.Property(t => t.Code).HasMaxLength(DocumentType.CodeMaxLength);
        builder.HasIndex(t => new { t.ClientId, t.Code }).IsUnique();
        builder.Property(t => t.Name).HasMaxLength(DocumentType.NameMaxLength);

        // Every existing type is Standard (M6); only the clinic's report types are Clinical.
        builder.Property(t => t.Sensitivity).HasDefaultValue(DocumentSensitivity.Standard).HasSentinel(DocumentSensitivity.Standard);
        builder.ToTable(t => t.HasCheckConstraint("CK_DocumentTypes_Code", "\"Code\" ~ '^[A-Z0-9_]+$'"));
    }
}

internal sealed class PackageRequiredDocumentTypeConfiguration : IEntityTypeConfiguration<PackageRequiredDocumentType>
{
    public void Configure(EntityTypeBuilder<PackageRequiredDocumentType> builder)
    {
        builder.HasIndex(r => new { r.ClientId, r.PackageId, r.DocumentTypeId }).IsUnique();
        builder.HasOne(r => r.Package).WithMany()
            .HasForeignKey(r => new { r.ClientId, r.PackageId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(r => r.DocumentType).WithMany()
            .HasForeignKey(r => new { r.ClientId, r.DocumentTypeId })
            .HasPrincipalKey(t => new { t.ClientId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // D1: Required (every existing row), Optional or Conditional; only a Conditional row has a condition.
        builder.Property(r => r.Level).HasDefaultValue(RequirementLevel.Required).HasSentinel(RequirementLevel.Required);
        builder.Property(r => r.Condition).HasMaxLength(MedicalRequestDocumentRequirement.ConditionMaxLength);
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_PackageRequiredDocumentTypes_Condition", "\"Condition\" IS NULL OR \"Level\" = 'Conditional'"));
    }
}

internal sealed class MedicalRequestAttachmentConfiguration : IEntityTypeConfiguration<MedicalRequestAttachment>
{
    public void Configure(EntityTypeBuilder<MedicalRequestAttachment> builder)
    {
        // Restrict, not cascade: a request is never deleted with its attachments' rows gone and their files left behind.
        builder.HasOne(a => a.MedicalRequest).WithMany()
            .HasForeignKey(a => new { a.ClientId, a.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(a => a.DocumentType).WithMany()
            .HasForeignKey(a => new { a.ClientId, a.DocumentTypeId })
            .HasPrincipalKey(t => new { t.ClientId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(a => a.OriginalFileName).HasMaxLength(MedicalRequestAttachment.OriginalFileNameMaxLength);
        builder.Property(a => a.ContentType).HasMaxLength(MedicalRequestAttachment.ContentTypeMaxLength);
        builder.Property(a => a.Sha256).HasMaxLength(MedicalRequestAttachment.Sha256Length).IsFixedLength();
        builder.Property(a => a.StorageKey).HasMaxLength(MedicalRequestAttachment.StorageKeyMaxLength);
        builder.Property(a => a.IncludeInRequest).HasDefaultValue(true);
        // S6: the workflow stage; every earlier row is a Step 4 upload.
        builder.Property(a => a.Stage).HasMaxLength(DocumentStage.MaxLength).HasDefaultValue(DocumentStage.RequestCreation);
        builder.HasIndex(a => a.StorageKey).IsUnique();

        // The final documents' links (R12) point at (client, request, attachment): the request's own attachment only.
        builder.HasAlternateKey(a => new { a.ClientId, a.MedicalRequestId, a.Id });

        // The request's attachments that aren't deleted (listing and counting), and the duplicate check's final
        // guarantee: the same content once per request.
        builder.HasIndex(a => new { a.ClientId, a.MedicalRequestId, a.Sha256 }).IsUnique()
            .HasFilter("\"DeletedAt\" IS NULL")
            .HasDatabaseName("IX_MedicalRequestAttachments_Active");

        // PostgreSQL's xmin: changes on every update of this row only (section 13.7).
        builder.Property(a => a.Version).IsRowVersion();

        // Document verification (D2, D5): the review, and the document this one replaces (same request, once only).
        builder.Property(a => a.ReviewNote).HasMaxLength(MedicalRequestAttachment.ReviewTextMaxLength);
        builder.Property(a => a.RejectionReasonCode).HasMaxLength(DocumentRejectionReason.CodeMaxLength);
        builder.HasOne<MedicalRequestAttachment>().WithOne()
            .HasForeignKey<MedicalRequestAttachment>(a => new { a.ClientId, a.MedicalRequestId, a.ReplacesAttachmentId })
            .HasPrincipalKey<MedicalRequestAttachment>(a => new { a.ClientId, a.MedicalRequestId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => new { a.ClientId, a.MedicalRequestId, a.ReplacesAttachmentId })
            .IsUnique()
            .HasFilter("\"ReplacesAttachmentId\" IS NOT NULL")
            .HasDatabaseName("IX_MedicalRequestAttachments_Replaces");

        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "CK_MedicalRequestAttachments_ContentType",
                "\"ContentType\" IN ('application/pdf', 'image/jpeg', 'image/png')");
            t.HasCheckConstraint(
                "CK_MedicalRequestAttachments_SizeBytes",
                $"\"SizeBytes\" BETWEEN 1 AND {AttachmentRules.MaxFileBytes}");
            t.HasCheckConstraint("CK_MedicalRequestAttachments_Sha256", "\"Sha256\" ~ '^[0-9a-f]{64}$'");
            t.HasCheckConstraint("CK_MedicalRequestAttachments_OriginalFileName", "length(btrim(\"OriginalFileName\")) > 0");
            t.HasCheckConstraint("CK_MedicalRequestAttachments_Deleted", "\"DeletedBy\" IS NULL OR \"DeletedAt\" IS NOT NULL");
            t.HasCheckConstraint(
                "CK_MedicalRequestAttachments_Rejection",
                "(\"RejectionReasonCode\" IS NOT NULL) = (\"VerificationStatus\" IS NOT DISTINCT FROM 'Rejected')");
            t.HasCheckConstraint(
                "CK_MedicalRequestAttachments_Review",
                "\"VerificationStatus\" IS NULL OR \"Stage\" = 'request-creation'");
            t.HasCheckConstraint(
                "CK_MedicalRequestAttachments_Reviewed",
                "(\"ReviewedAt\" IS NULL) = (\"ReviewedBy\" IS NULL)"
                + " AND (\"ReviewedAt\" IS NULL OR \"VerificationStatus\" IN ('Verified', 'Rejected'))"
                + " AND (\"VerificationStatus\" IS DISTINCT FROM 'Rejected' OR \"ReviewedAt\" IS NOT NULL)"
                + " AND (\"VerificationStatus\" IS DISTINCT FROM 'Verified' OR \"ReviewedAt\" IS NOT NULL OR \"VerificationBackfilled\")");
            t.HasCheckConstraint(
                "CK_MedicalRequestAttachments_Stage",
                $"\"Stage\" IN ({string.Join(", ", DocumentStage.Stored.Select(stage => $"'{stage}'"))})");
        });
    }
}
