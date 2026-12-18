using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Document verification (medical-request-document-verification.md, D1 to D5). Every reference includes ClientId, and
// a request's own rows include its id, so the database refuses a link to another client's or another request's row.

/// <summary>The request's requirements snapshot, written at submission (D1).</summary>
internal sealed class MedicalRequestDocumentRequirementConfiguration : IEntityTypeConfiguration<MedicalRequestDocumentRequirement>
{
    public void Configure(EntityTypeBuilder<MedicalRequestDocumentRequirement> builder)
    {
        builder.HasOne<MedicalRequest>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.DocumentType).WithMany()
            .HasForeignKey(r => new { r.ClientId, r.DocumentTypeId })
            .HasPrincipalKey(t => new { t.ClientId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // One row per type, and the review history's link to a requirement of the same request.
        builder.HasIndex(r => new { r.ClientId, r.MedicalRequestId, r.DocumentTypeId }).IsUnique();
        builder.HasAlternateKey(r => new { r.ClientId, r.MedicalRequestId, r.Id });

        builder.Property(r => r.Condition).HasMaxLength(MedicalRequestDocumentRequirement.ConditionMaxLength);
        builder.Property(r => r.OverrideReason).HasMaxLength(MedicalRequestDocumentRequirement.OverrideReasonMaxLength);
        builder.Property(r => r.Version).IsRowVersion();

        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "CK_MedicalRequestDocumentRequirements_Override",
                "(\"OverrideApplies\" IS NULL) = (\"OverrideReason\" IS NULL) AND (\"OverrideApplies\" IS NULL) = (\"OverrideAt\" IS NULL)"
                + " AND (\"OverrideApplies\" IS NULL OR \"Level\" = 'Conditional')");
            t.HasCheckConstraint(
                "CK_MedicalRequestDocumentRequirements_Evaluation",
                "\"Level\" = 'Conditional' OR \"Evaluation\" = 'Applies'");
        });
    }
}

/// <summary>The review history (D3 to D5): append-only (the trigger is in the DocumentVerificationData migration).</summary>
internal sealed class MedicalRequestDocumentReviewConfiguration : IEntityTypeConfiguration<MedicalRequestDocumentReview>
{
    public void Configure(EntityTypeBuilder<MedicalRequestDocumentReview> builder)
    {
        builder.HasOne<MedicalRequest>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalRequestAttachment>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.MedicalRequestId, r.AttachmentId })
            .HasPrincipalKey(a => new { a.ClientId, a.MedicalRequestId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalRequestAttachment>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.MedicalRequestId, r.NewAttachmentId })
            .HasPrincipalKey(a => new { a.ClientId, a.MedicalRequestId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalRequestDocumentRequirement>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.MedicalRequestId, r.RequirementId })
            .HasPrincipalKey(q => new { q.ClientId, q.MedicalRequestId, q.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(r => r.Code).HasMaxLength(DocumentRejectionReason.CodeMaxLength);
        builder.HasIndex(r => new { r.ClientId, r.MedicalRequestId, r.ActedAt });

        // One row per command: a reused key can't save a second review.
        builder.HasIndex(r => new { r.ClientId, r.MedicalRequestId, r.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("IX_MedicalRequestDocumentReviews_IdempotencyKey");

        builder.ToTable(t => t.HasCheckConstraint(
            "CK_MedicalRequestDocumentReviews_Target",
            "(\"Action\" IN ('Verified', 'Rejected') AND \"AttachmentId\" IS NOT NULL AND \"NewAttachmentId\" IS NULL AND \"RequirementId\" IS NULL)"
            + " OR (\"Action\" = 'Replaced' AND \"AttachmentId\" IS NOT NULL AND \"NewAttachmentId\" IS NOT NULL AND \"RequirementId\" IS NULL)"
            + " OR (\"Action\" = 'ApplicabilitySet' AND \"AttachmentId\" IS NULL AND \"NewAttachmentId\" IS NULL AND \"RequirementId\" IS NOT NULL)"));
    }
}

/// <summary>The client's rejection reasons (D5), a lookup like the cancel reasons.</summary>
internal sealed class DocumentRejectionReasonConfiguration : IEntityTypeConfiguration<DocumentRejectionReason>
{
    public void Configure(EntityTypeBuilder<DocumentRejectionReason> builder)
    {
        builder.Property(r => r.Code).HasMaxLength(DocumentRejectionReason.CodeMaxLength);
        builder.Property(r => r.Name).HasMaxLength(DocumentRejectionReason.NameMaxLength);
        builder.HasIndex(r => new { r.ClientId, r.Code }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_DocumentRejectionReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'"));
    }
}
