using System.Text.Json;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Crew;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Crew Medical Records (crew-medical-records.md, decision 1). Every reference includes the client, and the crew member
// where both rows have one, so the database refuses a link to someone else's record.

internal sealed class MedicalRecordEntryConfiguration : IEntityTypeConfiguration<MedicalRecordEntry>
{
    public void Configure(EntityTypeBuilder<MedicalRecordEntry> builder)
    {
        builder.HasAlternateKey(e => new { e.ClientId, e.CrewMemberId, e.Id });
        builder.HasOne<CrewMember>().WithMany()
            .HasForeignKey(e => new { e.ClientId, e.CrewMemberId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(e => new { e.ClientId, e.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesRequest(e => new { e.ClientId, e.MedicalRequestId });
        builder.ReferencesUser(e => new { e.ClientId, e.ConfirmedBy });
        builder.HasOne<MedicalRecordEntry>().WithMany()
            .HasForeignKey(e => new { e.ClientId, e.CrewMemberId, e.SupersedesEntryId })
            .HasPrincipalKey(e => new { e.ClientId, e.CrewMemberId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Vessel>().WithMany()
            .HasForeignKey(e => new { e.ClientId, e.StartVesselId })
            .HasPrincipalKey(v => new { v.ClientId, v.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<RecordUpdate>().WithMany()
            .HasForeignKey(e => new { e.ClientId, e.CrewMemberId, e.RecordUpdateId })
            .HasPrincipalKey(u => new { u.ClientId, u.CrewMemberId, u.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_MedicalRecordEntries_RecordUpdate");
        builder.HasIndex(e => new { e.ClientId, e.RecordUpdateId }).IsUnique()
            .HasFilter("\"RecordUpdateId\" IS NOT NULL")
            .HasDatabaseName("IX_MedicalRecordEntries_RecordUpdate");

        // One draft per author, crew member and mode: starting again opens it, so drafts with health data don't pile up.
        // A record update's draft goes with its update, which has its own index.
        builder.HasIndex(e => new { e.ClientId, e.CreatedBy, e.CrewMemberId, e.Kind }).IsUnique()
            .HasFilter("\"Status\" = 'Draft' AND \"SupersedesEntryId\" IS NULL AND \"RecordUpdateId\" IS NULL")
            .HasDatabaseName("IX_MedicalRecordEntries_OneDraft");
        builder.HasIndex(e => new { e.ClientId, e.CreatedBy, e.CrewMemberId }).IsUnique()
            .HasFilter("\"Status\" = 'Draft' AND \"SupersedesEntryId\" IS NOT NULL AND \"RecordUpdateId\" IS NULL")
            .HasDatabaseName("IX_MedicalRecordEntries_OneUpdateDraft");

        builder.Property(e => e.RecordNumber).HasMaxLength(RecordNumber.MaxLength);
        builder.HasIndex(e => new { e.ClientId, e.RecordNumber }).IsUnique()
            .HasFilter("\"RecordNumber\" IS NOT NULL");

        // One current record per medical request (decision 2).
        builder.HasIndex(e => new { e.ClientId, e.MedicalRequestId }).IsUnique()
            .HasFilter("\"MedicalRequestId\" IS NOT NULL AND \"Status\" = 'Active'")
            .HasDatabaseName("IX_MedicalRecordEntries_ActiveRequest");

        // A finalize key belongs to its request, so only the wizard's keys are unique here.
        builder.HasIndex(e => new { e.ClientId, e.IdempotencyKey }).IsUnique()
            .HasFilter("\"IdempotencyKey\" IS NOT NULL AND \"Source\" <> 'MedicalRequest'")
            .HasDatabaseName("IX_MedicalRecordEntries_IdempotencyKey");

        // A crew member's history, newest exam first.
        builder.HasIndex(e => new { e.ClientId, e.CrewMemberId, e.Status, e.ExamDate });

        builder.PrimitiveCollection(e => e.Coverage).ElementType(e => e.HasConversion(typeof(string)));
        builder.Property(e => e.DecidesStatus).HasDefaultValue(true).HasSentinel(true);
        builder.Property(e => e.PurposeOtherText).HasMaxLength(MedicalRecordEntry.OtherTextMaxLength);
        builder.Property(e => e.CoverageOtherText).HasMaxLength(MedicalRecordEntry.OtherTextMaxLength);
        builder.Property(e => e.ExternalProvider).HasMaxLength(MedicalRecordEntry.ProviderMaxLength);
        builder.Property(e => e.PhysicianName).HasMaxLength(MedicalRecordEntry.PhysicianMaxLength);
        builder.Property(e => e.PhysicianLicense).HasMaxLength(MedicalRecordEntry.LicenseMaxLength);
        builder.Property(e => e.RestrictionSummary).HasMaxLength(MedicalRecordEntry.RestrictionSummaryMaxLength);
        builder.Property(e => e.Notes).HasMaxLength(MedicalRecordEntry.NotesMaxLength);
        builder.Property(e => e.ReviewNotes).HasMaxLength(MedicalRecordEntry.NotesMaxLength);
        builder.Property(e => e.Version).IsRowVersion();
        builder.Ignore(e => e.IsActiveExam);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "CK_MedicalRecordEntries_Created",
                "(\"Status\" = 'Draft') = (\"RecordNumber\" IS NULL) AND (\"Status\" = 'Draft') = (\"ConfirmedBy\" IS NULL)"
                + " AND (\"Status\" = 'Draft') = (\"ConfirmedAt\" IS NULL) AND (\"Status\" = 'Draft') = (\"IdempotencyKey\" IS NULL)");
            t.HasCheckConstraint(
                "CK_MedicalRecordEntries_Exam",
                "(\"Kind\" = 'CertificateFiling' AND \"Outcome\" IS NULL) OR (\"Kind\" = 'MedicalRecord' AND (\"Status\" = 'Draft'"
                + " OR (\"Purpose\" IS NOT NULL AND \"ExamDate\" IS NOT NULL AND \"Outcome\" IS NOT NULL"
                + " AND (\"Outcome\" <> 'FitWithRestrictions' OR \"RestrictionSummary\" IS NOT NULL))))");
        });
    }
}

internal sealed class CrewCertificateConfiguration : IEntityTypeConfiguration<CrewCertificate>
{
    public void Configure(EntityTypeBuilder<CrewCertificate> builder)
    {
        builder.HasAlternateKey(c => new { c.ClientId, c.CrewMemberId, c.CertificateTypeId, c.Id });
        builder.HasOne(c => c.Entry).WithMany()
            .HasForeignKey(c => new { c.ClientId, c.CrewMemberId, c.EntryId })
            .HasPrincipalKey(e => new { e.ClientId, e.CrewMemberId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CrewCertificateType>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.CertificateTypeId })
            .HasPrincipalKey(t => new { t.ClientId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(c => c.ReplacedBy).WithMany()
            .HasForeignKey(c => new { c.ClientId, c.CrewMemberId, c.CertificateTypeId, c.ReplacedById })
            .HasPrincipalKey(c => new { c.ClientId, c.CrewMemberId, c.CertificateTypeId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CrewRecordAttachment>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.CrewRecordAttachmentId })
            .HasPrincipalKey(a => new { a.ClientId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalRequestAttachment>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.MedicalRequestId, c.MedicalRequestAttachmentId })
            .HasPrincipalKey(a => new { a.ClientId, a.MedicalRequestId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesUser(c => new { c.ClientId, c.WithdrawnBy });
        builder.HasOne<CrewCertificate>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.CrewMemberId, c.CertificateTypeId, c.ReplacesCertificateId })
            .HasPrincipalKey(c => new { c.ClientId, c.CrewMemberId, c.CertificateTypeId, c.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_CrewCertificates_ReplacesCertificate");

        builder.Property(c => c.Issuer).HasMaxLength(CrewCertificate.IssuerMaxLength);
        builder.Property(c => c.Number).HasMaxLength(CrewCertificate.NumberMaxLength);
        builder.Property(c => c.WithdrawnReason).HasMaxLength(CrewCertificate.ReasonMaxLength);
        builder.Property(c => c.Version).IsRowVersion();
        builder.Ignore(c => c.IsUsable);

        // The Certificate and Expiry filters, and a crew member's certificates in use.
        builder.HasIndex(c => new { c.ClientId, c.CertificateTypeId, c.ExpiresOn })
            .HasFilter("\"State\" = 'Current'")
            .HasDatabaseName("IX_CrewCertificates_Expiry");
        builder.HasIndex(c => new { c.ClientId, c.CrewMemberId, c.State });
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_CrewCertificates_File", "\"CrewRecordAttachmentId\" IS NULL OR \"MedicalRequestAttachmentId\" IS NULL");
            t.HasCheckConstraint("CK_CrewCertificates_Request", "(\"MedicalRequestId\" IS NULL) = (\"MedicalRequestAttachmentId\" IS NULL)");
            t.HasCheckConstraint(
                "CK_CrewCertificates_State",
                "(\"State\" = 'Replaced') = (\"ReplacedById\" IS NOT NULL) AND (\"State\" = 'Withdrawn') = (\"WithdrawnAt\" IS NOT NULL)"
                + " AND (\"WithdrawnAt\" IS NULL) = (\"WithdrawnBy\" IS NULL) AND (\"WithdrawnAt\" IS NULL) = (\"WithdrawnReason\" IS NULL)");
        });
    }
}

internal sealed class CrewCertificateWithdrawalConfiguration : IEntityTypeConfiguration<CrewCertificateWithdrawal>
{
    public void Configure(EntityTypeBuilder<CrewCertificateWithdrawal> builder)
    {
        builder.HasOne<MedicalRecordEntry>().WithMany()
            .HasForeignKey(w => new { w.ClientId, w.CrewMemberId, w.EntryId })
            .HasPrincipalKey(e => new { e.ClientId, e.CrewMemberId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CrewCertificate>().WithMany()
            .HasForeignKey(w => new { w.ClientId, w.CrewMemberId, w.CertificateId })
            .HasPrincipalKey(c => new { c.ClientId, c.CrewMemberId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(w => new { w.ClientId, w.EntryId, w.CertificateId }).IsUnique();
        builder.Property(w => w.Reason).HasMaxLength(CrewCertificate.ReasonMaxLength);
    }
}

internal sealed class MedicalRequestRenewalConfiguration : IEntityTypeConfiguration<MedicalRequestRenewal>
{
    public void Configure(EntityTypeBuilder<MedicalRequestRenewal> builder)
    {
        builder.ReferencesRequest(r => new { r.ClientId, r.MedicalRequestId });
        builder.HasOne<MedicalRecordEntry>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.CrewMemberId, r.RecordEntryId })
            .HasPrincipalKey(e => new { e.ClientId, e.CrewMemberId, e.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_MedicalRequestRenewals_Record");
        builder.HasIndex(r => new { r.ClientId, r.MedicalRequestId }).IsUnique();
    }
}

internal sealed class CrewCertificateTypeConfiguration : IEntityTypeConfiguration<CrewCertificateType>
{
    public void Configure(EntityTypeBuilder<CrewCertificateType> builder)
    {
        builder.HasAlternateKey(t => new { t.ClientId, t.Id });
        builder.Property(t => t.Code).HasMaxLength(CrewCertificateType.CodeMaxLength);
        builder.Property(t => t.Name).HasMaxLength(CrewCertificateType.NameMaxLength);
        builder.HasIndex(t => new { t.ClientId, t.Code }).IsUnique();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_CrewCertificateTypes_Code", "\"Code\" ~ '^[A-Z0-9_]+$'");
            t.HasCheckConstraint(
                "CK_CrewCertificateTypes_Months",
                "(\"DefaultMonths\" IS NULL OR \"DefaultMonths\" >= 1) AND (\"MaxMonths\" IS NULL OR \"MaxMonths\" >= COALESCE(\"DefaultMonths\", 1))"
                + " AND (NOT \"UsesClearanceValidity\" OR (\"DefaultMonths\" IS NULL AND \"MaxMonths\" IS NULL))");
        });
    }
}

internal sealed class CertificateRequirementConfiguration : IEntityTypeConfiguration<CertificateRequirement>
{
    public const int ConditionMaxLength = 500;

    public void Configure(EntityTypeBuilder<CertificateRequirement> builder)
    {
        builder.HasOne<CrewCertificateType>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.CertificateTypeId })
            .HasPrincipalKey(t => new { t.ClientId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.Condition).HasMaxLength(ConditionMaxLength);
    }
}

internal sealed class CrewRecordAttachmentConfiguration : IEntityTypeConfiguration<CrewRecordAttachment>
{
    public void Configure(EntityTypeBuilder<CrewRecordAttachment> builder)
    {
        builder.HasAlternateKey(a => new { a.ClientId, a.Id });
        builder.HasOne(a => a.Entry).WithMany()
            .HasForeignKey(a => new { a.ClientId, a.CrewMemberId, a.EntryId })
            .HasPrincipalKey(e => new { e.ClientId, e.CrewMemberId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DocumentType>().WithMany()
            .HasForeignKey(a => new { a.ClientId, a.DocumentTypeId })
            .HasPrincipalKey(t => new { t.ClientId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesUser(a => new { a.ClientId, a.DeletedBy });

        builder.Property(a => a.OriginalFileName).HasMaxLength(MedicalRequestAttachment.OriginalFileNameMaxLength);
        builder.Property(a => a.ContentType).HasMaxLength(MedicalRequestAttachment.ContentTypeMaxLength);
        builder.Property(a => a.Sha256).HasMaxLength(MedicalRequestAttachment.Sha256Length).IsFixedLength();
        builder.Property(a => a.StorageKey).HasMaxLength(MedicalRequestAttachment.StorageKeyMaxLength);
        builder.HasIndex(a => a.StorageKey).IsUnique();

        // The same content once per record.
        builder.HasIndex(a => new { a.ClientId, a.EntryId, a.Sha256 }).IsUnique()
            .HasFilter("\"DeletedAt\" IS NULL")
            .HasDatabaseName("IX_CrewRecordAttachments_Active");
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_CrewRecordAttachments_Size", "\"SizeBytes\" > 0");
            t.HasCheckConstraint("CK_CrewRecordAttachments_Deleted", "(\"DeletedAt\" IS NULL) = (\"DeletedBy\" IS NULL)");
        });
    }
}

internal sealed class CrewMedicalProfileConfiguration : IEntityTypeConfiguration<CrewMedicalProfile>
{
    public void Configure(EntityTypeBuilder<CrewMedicalProfile> builder)
    {
        builder.HasOne<CrewMember>().WithMany()
            .HasForeignKey(p => new { p.ClientId, p.CrewMemberId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalRecordEntry>().WithMany()
            .HasForeignKey(p => new { p.ClientId, p.CrewMemberId, p.CurrentEntryId })
            .HasPrincipalKey(e => new { e.ClientId, e.CrewMemberId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // The target of CrewProfiles' INSERT … ON CONFLICT ("ClientId", "CrewMemberId").
        builder.HasIndex(p => new { p.ClientId, p.CrewMemberId }).IsUnique();
        builder.HasIndex(p => new { p.ClientId, p.MedicalStatus });
        builder.HasIndex(p => new { p.ClientId, p.CriticalMissing, p.CriticalExpiry });
        builder.HasIndex(p => new { p.ClientId, p.NextExpiry });
        builder.Property(p => p.Version).IsRowVersion();
        builder.Ignore(p => p.Facts);
    }
}

internal sealed class RecordUpdateRequestConfiguration : IEntityTypeConfiguration<RecordUpdateRequest>
{
    public void Configure(EntityTypeBuilder<RecordUpdateRequest> builder)
    {
        builder.HasAlternateKey(r => new { r.ClientId, r.Id });
        builder.HasOne<CrewMember>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.CrewMemberId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalRecordEntry>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.CrewMemberId, r.FulfilledByEntryId })
            .HasPrincipalKey(e => new { e.ClientId, e.CrewMemberId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesUser(r => new { r.ClientId, r.RequestedBy });
        builder.ReferencesUser(r => new { r.ClientId, r.AssigneeUserId });
        builder.ReferencesUser(r => new { r.ClientId, r.ClosedBy });

        // The backstop of the profile's lock.
        builder.HasIndex(r => new { r.ClientId, r.CrewMemberId }).IsUnique()
            .HasFilter("\"Status\" = 'Open'")
            .HasDatabaseName("IX_RecordUpdateRequests_OneOpen");
        builder.HasIndex(r => new { r.ClientId, r.IdempotencyKey }).IsUnique();

        builder.Property(r => r.ReasonCode).HasMaxLength(RecordUpdateReason.CodeMaxLength);
        builder.Property(r => r.Version).IsRowVersion();
        builder.Ignore(r => r.IsOpen);
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_RecordUpdateRequests_Closed",
            "(\"Status\" = 'Open') = (\"ClosedAt\" IS NULL) AND (\"ClosedAt\" IS NULL) = (\"ClosedBy\" IS NULL)"
            + " AND (\"FulfilledByEntryId\" IS NULL OR \"Status\" = 'Fulfilled')"));
    }
}

internal sealed class RecordUpdateConfiguration : IEntityTypeConfiguration<RecordUpdate>
{
    private static readonly JsonSerializerOptions ChangesJson = new(JsonSerializerDefaults.Web) { IgnoreReadOnlyProperties = true };

    public void Configure(EntityTypeBuilder<RecordUpdate> builder)
    {
        builder.HasAlternateKey(u => new { u.ClientId, u.Id });
        builder.HasAlternateKey(u => new { u.ClientId, u.CrewMemberId, u.Id });
        builder.HasOne<CrewMember>().WithMany()
            .HasForeignKey(u => new { u.ClientId, u.CrewMemberId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CrewCertificate>().WithMany()
            .HasForeignKey(u => new { u.ClientId, u.CrewMemberId, u.CertificateId })
            .HasPrincipalKey(c => new { c.ClientId, c.CrewMemberId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalRecordEntry>().WithMany()
            .HasForeignKey(u => new { u.ClientId, u.CrewMemberId, u.EntryId })
            .HasPrincipalKey(e => new { e.ClientId, e.CrewMemberId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CrewDeployment>().WithMany()
            .HasForeignKey(u => new { u.ClientId, u.CrewMemberId, u.DeploymentId })
            .HasPrincipalKey(d => new { d.ClientId, d.CrewMemberId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesUser(u => new { u.ClientId, u.ClosedBy });

        // One draft per author and crew member: starting again opens it.
        builder.HasIndex(u => new { u.ClientId, u.CreatedBy, u.CrewMemberId }).IsUnique()
            .HasFilter("\"Status\" = 'Draft'")
            .HasDatabaseName("IX_RecordUpdates_OneDraft");

        // One pending update per record: the backstop of the profile's lock.
        builder.HasIndex(u => new { u.ClientId, u.CertificateId }).IsUnique()
            .HasFilter("\"Status\" = 'PendingApproval' AND \"CertificateId\" IS NOT NULL")
            .HasDatabaseName("IX_RecordUpdates_OnePendingCertificate");
        builder.HasIndex(u => new { u.ClientId, u.EntryId }).IsUnique()
            .HasFilter("\"Status\" = 'PendingApproval' AND \"EntryId\" IS NOT NULL")
            .HasDatabaseName("IX_RecordUpdates_OnePendingEntry");
        builder.HasIndex(u => new { u.ClientId, u.CrewMemberId, u.Status });
        builder.HasIndex(u => new { u.ClientId, u.Number }).IsUnique()
            .HasFilter("\"Number\" IS NOT NULL");
        builder.HasIndex(u => new { u.ClientId, u.SubmitKey }).IsUnique()
            .HasFilter("\"SubmitKey\" IS NOT NULL");

        builder.Property(u => u.ReasonCode).HasMaxLength(RecordUpdateReason.CodeMaxLength);
        builder.Property(u => u.Number).HasMaxLength(RecordChangeNumber.MaxLength);
        builder.Property(u => u.Changes)
            .HasColumnType("jsonb")
            .HasConversion(
                changes => JsonSerializer.Serialize(changes, ChangesJson),
                json => JsonSerializer.Deserialize<List<RecordFieldChange>>(json, ChangesJson) ?? new List<RecordFieldChange>(),
                new ValueComparer<List<RecordFieldChange>>(
                    (a, b) => a!.SequenceEqual(b!),
                    changes => changes.Aggregate(0, (hash, change) => HashCode.Combine(hash, change.GetHashCode())),
                    changes => changes.ToList()));
        builder.Property(u => u.Version).IsRowVersion();
        builder.Ignore(u => u.IsDraft);
        builder.Ignore(u => u.IsPending);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "CK_RecordUpdates_Subject",
                "CASE \"Type\" WHEN 'Add' THEN \"CertificateId\" IS NULL AND \"EntryId\" IS NULL"
                + " WHEN 'Correct' THEN (\"CertificateId\" IS NULL) <> (\"EntryId\" IS NULL)"
                + " ELSE \"CertificateId\" IS NOT NULL AND \"EntryId\" IS NULL END");
            t.HasCheckConstraint(
                "CK_RecordUpdates_Submitted",
                "(\"Status\" = 'Draft') = (\"Number\" IS NULL) AND (\"Number\" IS NULL) = (\"SubmittedAt\" IS NULL) AND (\"Number\" IS NULL) = (\"SubmitKey\" IS NULL)");
            t.HasCheckConstraint(
                "CK_RecordUpdates_Closed",
                "(\"Status\" IN ('Draft', 'PendingApproval')) = (\"ClosedAt\" IS NULL) AND (\"ClosedAt\" IS NULL) = (\"ClosedBy\" IS NULL)");
        });
    }
}

internal sealed class CrewMedicalReviewConfiguration : IEntityTypeConfiguration<CrewMedicalReview>
{
    public void Configure(EntityTypeBuilder<CrewMedicalReview> builder)
    {
        builder.HasOne<CrewMember>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.CrewMemberId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.ClientId, r.CrewMemberId }).IsUnique();
        builder.HasIndex(r => new { r.ClientId, r.NextReviewOn });
        builder.Property(r => r.Version).IsRowVersion();
    }
}

internal sealed class RecordUpdateReasonConfiguration : IEntityTypeConfiguration<RecordUpdateReason>
{
    public void Configure(EntityTypeBuilder<RecordUpdateReason> builder)
    {
        builder.Property(r => r.Code).HasMaxLength(RecordUpdateReason.CodeMaxLength);
        builder.Property(r => r.Name).HasMaxLength(RecordUpdateReason.NameMaxLength);
        builder.HasIndex(r => new { r.ClientId, r.Code }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_RecordUpdateReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'"));
    }
}
