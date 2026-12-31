using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class MedicalRequestConfiguration : IEntityTypeConfiguration<MedicalRequest>
{
    public void Configure(EntityTypeBuilder<MedicalRequest> builder)
    {
        builder.Property(r => r.RequestNumber).HasMaxLength(RequestNumber.MaxLength);
        builder.HasIndex(r => new { r.ClientId, r.RequestNumber }).IsUnique();
        builder.Property(r => r.RequestTypeOtherText).HasMaxLength(MedicalRequest.RequestTypeOtherTextMaxLength);
        builder.Property(r => r.Remarks).HasMaxLength(MedicalRequest.RemarksMaxLength);

        // Step 2 (Service & Coverage): the selected services, the package and the coverage.
        builder.HasMany(r => r.Services).WithOne()
            .HasForeignKey(s => new { s.ClientId, s.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<MedicalPackage>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.PackageId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.CoverageOverriddenFromPolicy).HasDefaultValue(false);

        // Step 3 (Clinic & Schedule): the appointment, as clinic-local wall time plus the clinic's zone (section 12.5).
        builder.Property(r => r.AppointmentTimeZoneId).HasMaxLength(Domain.Clinics.Clinic.TimeZoneIdMaxLength);
        builder.Property(r => r.ScheduleWarningsAcknowledged).HasDefaultValue(false);

        // Step 5 (Submit, section 14.11): the final number, who submitted it, the attestation, the idempotency key and
        // the readiness snapshot (jsonb), plus the status history.
        builder.Property(r => r.SubmissionNumber).HasMaxLength(SubmissionNumber.MaxLength);
        builder.HasIndex(r => new { r.ClientId, r.SubmissionNumber }).IsUnique();
        builder.Property(r => r.SubmissionAttested).HasDefaultValue(false);
        builder.Property(r => r.ReadinessSnapshot).HasColumnType("jsonb");
        builder.HasMany(r => r.StatusHistory).WithOne()
            .HasForeignKey(h => new { h.ClientId, h.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // The Clinic Scheduled stage (section 10.6): the clinic's confirmation, the procedures and the reschedules.
        builder.Property(r => r.ScheduleReference).HasMaxLength(ScheduleReferenceNumber.MaxLength);
        builder.Property(r => r.RescheduleCount).HasDefaultValue(0);
        builder.HasMany(r => r.Procedures).WithOne()
            .HasForeignKey(p => new { p.ClientId, p.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(r => r.ScheduleChanges).WithOne()
            .HasForeignKey(c => new { c.ClientId, c.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // The Medical Examination stage (section 11.3): the check-in and the procedures' progress history.
        builder.HasMany(r => r.ProcedureChanges).WithOne()
            .HasForeignKey(c => new { c.ClientId, c.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // The Results & Clearance stage (section 12): the history and the final documents. The restriction summary is
        // health data: TODO(field-encryption) (R13).
        builder.HasMany(r => r.ResultChanges).WithOne()
            .HasForeignKey(c => new { c.ClientId, c.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        // Cascade: a link removed by a correction is deleted with it (the attachment itself stays).
        builder.HasMany(r => r.ResultDocuments).WithOne()
            .HasForeignKey(d => new { d.ClientId, d.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Property(r => r.RestrictionSummary).HasMaxLength(ClearanceRules.RestrictionSummaryMaxLength);

        // The Fit-to-Work / Final stage (section 13): who finalized it, the closing note and the disposition.
        builder.Property(r => r.ClosingNote).HasMaxLength(FinalizationRules.ClosingNoteMaxLength);
        builder.Property(r => r.DispositionCode).HasMaxLength(DispositionReason.CodeMaxLength);

        // Cancel and Edit (medical-request-actions.md): the cancellation's reason, and the edits' history.
        builder.Property(r => r.CancelReasonCode).HasMaxLength(CancelReason.CodeMaxLength);
        builder.HasMany(r => r.DetailEdits).WithOne()
            .HasForeignKey(e => new { e.ClientId, e.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // Reopen (Part 2, decision 16): the cancelled request it was copied from, copied once.
        builder.HasOne<MedicalRequest>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.ReopenedFromId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.ClientId, r.ReopenedFromId }).IsUnique().HasFilter("\"ReopenedFromId\" IS NOT NULL");

        // PostgreSQL's xmin system column: changes on every update, so a stale save is detected.
        builder.Property(r => r.Version).IsRowVersion();

        builder.ReferencesCrewMember(r => r.CrewMember, r => new { r.ClientId, r.CrewMemberId });
        // ClinicId is optional: PostgreSQL skips the check while it is null.
        builder.ReferencesClinic(r => r.Clinic, r => new { r.ClientId, r.ClinicId });
        builder.HasOne<MedicalRequestPurpose>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RequestingUnit>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.RequestingUnitId })
            .HasPrincipalKey(u => new { u.ClientId, u.Id })
            .OnDelete(DeleteBehavior.Restrict);
        // The deployment must be the same crew member's: the key includes CrewMemberId. Optional (null skips the check).
        builder.HasOne<CrewDeployment>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.CrewMemberId, r.DeploymentId })
            .HasPrincipalKey(d => new { d.ClientId, d.CrewMemberId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.ClientId, r.Stage });
        builder.HasIndex(r => new { r.ClientId, r.RequestedAt });
        builder.HasIndex(r => new { r.ClientId, r.CompletedAt });
        // "My drafts" (and later My Requests): a user's requests by status.
        builder.HasIndex(r => new { r.ClientId, r.CreatedBy, r.Stage });
        // Team Requests: a team's requests, newest first (medical-request-tracking.md, decision 3).
        builder.HasIndex(r => new { r.ClientId, r.RequestingUnitId, r.RequestedAt });
        // Step 3: bookings per clinic, day and slot (section 12.3).
        builder.HasIndex(r => new { r.ClientId, r.ClinicId, r.AppointmentDate });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequests_CompletedAt", "(\"Stage\" = 'Completed') = (\"CompletedAt\" IS NOT NULL)");
            t.HasCheckConstraint("CK_MedicalRequests_CompletedAfterRequested", "\"CompletedAt\" IS NULL OR \"CompletedAt\" >= \"RequestedAt\"");
            // C4: who, when and why together, and only on a cancelled request. A Cancelled request without them is
            // allowed (medical-request-actions.md, section 5); a discarded draft is deleted, not cancelled (draft.md, 14.25).
            t.HasCheckConstraint(
                "CK_MedicalRequests_Cancellation",
                "(\"CancelledAt\" IS NULL) = (\"CancelledBy\" IS NULL) "
                + "AND (\"CancelledAt\" IS NULL) = (\"CancelReasonCode\" IS NULL) "
                + "AND (\"CancelledAt\" IS NULL OR \"Stage\" = 'Cancelled')");
            t.HasCheckConstraint("CK_MedicalRequests_RequestedAt", "(\"Stage\" = 'Draft') = (\"RequestedAt\" IS NULL)");
            t.HasCheckConstraint("CK_MedicalRequests_RequestTypeOtherText", "(\"RequestType\" = 'Other') = (\"RequestTypeOtherText\" IS NOT NULL)");
            t.HasCheckConstraint("CK_MedicalRequests_RequestNumber", "\"RequestNumber\" ~ '^MR-[0-9]{4}-[0-9]{6,12}$'");
            // Step 5: a final number exactly when past Draft (section 14.4).
            t.HasCheckConstraint(
                "CK_MedicalRequests_SubmissionNumber",
                "(\"Stage\" = 'Draft') = (\"SubmissionNumber\" IS NULL) "
                + "AND (\"SubmissionNumber\" IS NULL OR \"SubmissionNumber\" ~ '^IMC-REQ-[0-9]{4}-[0-9]{6,12}$')");
            // Step 5: a submission through the wizard records its submitter, key, snapshot and attestation together;
            // requests that predate Step 5 (demo data) have none of them (section 14.6).
            t.HasCheckConstraint(
                "CK_MedicalRequests_Submission",
                "(\"SubmittedBy\" IS NULL) = (\"SubmissionIdempotencyKey\" IS NULL) "
                + "AND (\"SubmittedBy\" IS NULL) = (\"ReadinessSnapshot\" IS NULL) "
                + "AND (\"SubmittedBy\" IS NULL OR (\"SubmissionAttested\" AND \"Stage\" <> 'Draft')) "
                + "AND (\"SubmittedBy\" IS NOT NULL OR NOT \"SubmissionAttested\")");
            t.HasCheckConstraint(
                "CK_MedicalRequests_CompanySharePercent",
                "\"CompanySharePercent\" IS NULL OR (\"CoverageType\" = 'PartiallyCovered' AND \"CompanySharePercent\" BETWEEN 1 AND 99)");
            t.HasCheckConstraint(
                "CK_MedicalRequests_CoverageOverriddenFromPolicy",
                "NOT \"CoverageOverriddenFromPolicy\" OR \"CoverageType\" IS NOT NULL");
            // Step 3: a date and a start time together, with a clinic and the zone they are in; an acknowledgement
            // only with an appointment.
            t.HasCheckConstraint(
                "CK_MedicalRequests_Appointment",
                "(\"AppointmentDate\" IS NULL) = (\"AppointmentStartTime\" IS NULL) "
                + "AND (\"AppointmentDate\" IS NULL) = (\"AppointmentTimeZoneId\" IS NULL) "
                + "AND (\"AppointmentDate\" IS NULL OR \"ClinicId\" IS NOT NULL) "
                + "AND (\"AppointmentDate\" IS NOT NULL OR NOT \"ScheduleWarningsAcknowledged\")");
            // The clinic's confirmation (S3): reference, time and person together, with an appointment; a reference
            // in the agreed format. A reschedule can come before the confirmation, or clear it (request actions, decision 8).
            t.HasCheckConstraint(
                "CK_MedicalRequests_ScheduleConfirmation",
                "(\"ScheduleConfirmedAt\" IS NULL) = (\"ScheduleReference\" IS NULL) "
                + "AND (\"ScheduleConfirmedAt\" IS NULL) = (\"ScheduleConfirmedBy\" IS NULL) "
                + "AND (\"ScheduleConfirmedAt\" IS NULL OR \"AppointmentDate\" IS NOT NULL) "
                + "AND (\"ScheduleConfirmationDocumentId\" IS NULL OR \"ScheduleConfirmedAt\" IS NOT NULL) "
                + "AND \"RescheduleCount\" >= 0");
            // The results (R4, R5, R11): recorded all together, only after a check-in; a request without them
            // (older data) has none of them.
            t.HasCheckConstraint(
                "CK_MedicalRequests_Results",
                "(\"ResultsRecordedAt\" IS NULL) = (\"ResultsRecordedBy\" IS NULL) "
                + "AND (\"ResultsRecordedAt\" IS NULL) = (\"MedicalResult\" IS NULL) "
                + "AND (\"ResultsRecordedAt\" IS NULL) = (\"Clearance\" IS NULL) "
                + "AND (\"ResultsRecordedAt\" IS NULL) = (\"ResultsReleasedAt\" IS NULL) "
                + "AND (\"ResultsRecordedAt\" IS NULL OR \"CheckedInAt\" IS NOT NULL) "
                + "AND (\"ResultsRecordedAt\" IS NULL OR \"Stage\" IN ('ForReview', 'Completed')) "
                + "AND (\"ResultsReleasedAt\" IS NULL OR \"ResultsReleasedAt\" <= \"ResultsRecordedAt\")");
            t.HasCheckConstraint("CK_MedicalRequests_Clearance", ClearanceSql.Consistent);
            // The finalization (F9, F10): only a Completed request with recorded results, an outcome other than Pending
            // and its completion time; the note and the disposition only with it, the disposition only and always for
            // Not Cleared. Older Completed requests have none of it.
            t.HasCheckConstraint(
                "CK_MedicalRequests_Finalization",
                "(\"FinalizedBy\" IS NULL OR (\"Stage\" = 'Completed' AND \"CompletedAt\" IS NOT NULL "
                + "AND \"ResultsRecordedAt\" IS NOT NULL AND \"Clearance\" <> 'Pending')) "
                + "AND (\"ClosingNote\" IS NULL OR \"FinalizedBy\" IS NOT NULL) "
                + "AND (\"FinalizedBy\" IS NULL OR (\"Clearance\" = 'NotCleared') = (\"DispositionCode\" IS NOT NULL)) "
                + "AND (\"DispositionCode\" IS NULL OR \"FinalizedBy\" IS NOT NULL)");
            // The check-in (M3): time and person together, only on a confirmed schedule.
            t.HasCheckConstraint(
                "CK_MedicalRequests_CheckIn",
                "(\"CheckedInAt\" IS NULL) = (\"CheckedInBy\" IS NULL) "
                + "AND (\"CheckedInAt\" IS NULL OR \"ScheduleConfirmedAt\" IS NOT NULL)");
            t.HasCheckConstraint(
                "CK_MedicalRequests_ScheduleReference",
                $"\"ScheduleReference\" IS NULL OR \"ScheduleReference\" ~ '{ScheduleReferenceNumber.DatabasePattern}'");
        });
    }
}

internal sealed class MedicalRequestPurposeConfiguration : IEntityTypeConfiguration<MedicalRequestPurpose>
{
    public void Configure(EntityTypeBuilder<MedicalRequestPurpose> builder)
    {
        builder.HasAlternateKey(p => new { p.ClientId, p.Id });
        builder.Property(p => p.Code).HasMaxLength(MedicalRequestPurpose.CodeMaxLength);
        builder.HasIndex(p => new { p.ClientId, p.Code }).IsUnique();
        builder.Property(p => p.Name).HasMaxLength(MedicalRequestPurpose.NameMaxLength);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequestPurposes_Code", "\"Code\" ~ '^[A-Z0-9-]+$'");
            t.HasCheckConstraint(
                "CK_MedicalRequestPurposes_SlaTargetWorkingDays",
                $"\"SlaTargetWorkingDays\" IS NULL OR \"SlaTargetWorkingDays\" BETWEEN {MedicalRequestPurpose.MinSlaTargetWorkingDays} AND {MedicalRequestPurpose.MaxSlaTargetWorkingDays}");
        });
    }
}

internal sealed class RequestingUnitConfiguration : IEntityTypeConfiguration<RequestingUnit>
{
    public void Configure(EntityTypeBuilder<RequestingUnit> builder)
    {
        builder.HasAlternateKey(u => new { u.ClientId, u.Id });
        builder.Property(u => u.Code).HasMaxLength(RequestingUnit.CodeMaxLength);
        builder.HasIndex(u => new { u.ClientId, u.Code }).IsUnique();
        builder.Property(u => u.Name).HasMaxLength(RequestingUnit.NameMaxLength);
        builder.ToTable(t => t.HasCheckConstraint("CK_RequestingUnits_Code", "\"Code\" ~ '^[A-Z0-9-]+$'"));
    }
}

internal sealed class RequestNumberCounterConfiguration : IEntityTypeConfiguration<RequestNumberCounter>
{
    public void Configure(EntityTypeBuilder<RequestNumberCounter> builder)
    {
        // The target of RequestNumbers' INSERT … ON CONFLICT ("ClientId", "Series", "Year").
        builder.Property(c => c.Series).HasMaxLength(RequestNumberCounter.SeriesMaxLength).HasDefaultValue(RequestNumberCounter.DraftSeries);
        builder.HasIndex(c => new { c.ClientId, c.Series, c.Year }).IsUnique();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_RequestNumberCounters_LastNumber", "\"LastNumber\" >= 1");
            t.HasCheckConstraint("CK_RequestNumberCounters_Series", "\"Series\" IN ('MR', 'IMC-REQ', 'CMR', 'MRU', 'MSU', 'DCL')");
        });
    }
}
