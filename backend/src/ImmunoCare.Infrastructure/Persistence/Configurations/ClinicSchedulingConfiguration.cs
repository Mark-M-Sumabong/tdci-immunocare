using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// The Clinic Scheduled and Medical Examination stages (medical-request-detail.md, sections 10.6 and 11.3).

/// <summary>A request's procedures, copied from its package at confirmation (S4).</summary>
internal sealed class MedicalRequestProcedureConfiguration : IEntityTypeConfiguration<MedicalRequestProcedure>
{
    public void Configure(EntityTypeBuilder<MedicalRequestProcedure> builder)
    {
        builder.ToTable("MedicalRequestProcedures");
        builder.Property(p => p.Name).HasMaxLength(MedicalRequestProcedure.NameMaxLength);
        builder.HasIndex(p => new { p.ClientId, p.MedicalRequestId, p.SortOrder });
        builder.Property(p => p.WaiveReasonCode).HasMaxLength(WaiveReason.CodeMaxLength);
        builder.Property(p => p.ResultCode).HasMaxLength(ResultCode.CodeMaxLength);

        // The Medical Examination stage (section 11.3) needs the request's own row for each change, keyed by client.
        builder.HasAlternateKey(p => new { p.ClientId, p.Id });
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequestProcedures_Name", "length(btrim(\"Name\")) > 0");
            // A completed time only while Completed, a waive reason only while Waived (M4).
            t.HasCheckConstraint(
                "CK_MedicalRequestProcedures_Progress",
                "(\"Status\" = 'Completed') = (\"CompletedAt\" IS NOT NULL) "
                + "AND (\"Status\" = 'Waived') = (\"WaiveReasonCode\" IS NOT NULL)");
            // A result (R4): code, status, time and person together, only on a Completed procedure.
            t.HasCheckConstraint(
                "CK_MedicalRequestProcedures_Result",
                "(\"ResultCode\" IS NULL) = (\"ResultStatus\" IS NULL) "
                + "AND (\"ResultCode\" IS NULL) = (\"ResultRecordedAt\" IS NULL) "
                + "AND (\"ResultCode\" IS NULL) = (\"ResultRecordedBy\" IS NULL) "
                + "AND (\"ResultCode\" IS NULL OR \"Status\" = 'Completed')");
        });
    }
}

/// <summary>The reschedule history (S5): one row per reschedule, with its idempotency key.</summary>
internal sealed class MedicalRequestScheduleChangeConfiguration : IEntityTypeConfiguration<MedicalRequestScheduleChange>
{
    public void Configure(EntityTypeBuilder<MedicalRequestScheduleChange> builder)
    {
        builder.ToTable("MedicalRequestScheduleChanges");
        builder.Property(c => c.FromTimeZoneId).HasMaxLength(Clinic.TimeZoneIdMaxLength);
        builder.Property(c => c.ToTimeZoneId).HasMaxLength(Clinic.TimeZoneIdMaxLength);
        builder.Property(c => c.ReasonCode).HasMaxLength(RescheduleReason.CodeMaxLength);
        builder.Property(c => c.Note).HasMaxLength(MedicalRequestScheduleChange.NoteMaxLength);
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.FromClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.ToClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.ChangedAt });
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.IdempotencyKey })
            .IsUnique()
            .HasFilter("\"IdempotencyKey\" IS NOT NULL")
            .HasDatabaseName("IX_MedicalRequestScheduleChanges_IdempotencyKey");
    }
}

/// <summary>The procedures' progress history (M4): one row per changed procedure, with the update's idempotency key.</summary>
internal sealed class MedicalRequestProcedureChangeConfiguration : IEntityTypeConfiguration<MedicalRequestProcedureChange>
{
    public void Configure(EntityTypeBuilder<MedicalRequestProcedureChange> builder)
    {
        builder.ToTable("MedicalRequestProcedureChanges");
        builder.Property(c => c.ReasonCode).HasMaxLength(WaiveReason.CodeMaxLength);
        builder.HasOne<MedicalRequestProcedure>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.MedicalRequestProcedureId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.ChangedAt });

        // Not unique: one update changes several procedures under one key (the row lock serialises updates).
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.IdempotencyKey })
            .HasFilter("\"IdempotencyKey\" IS NOT NULL")
            .HasDatabaseName("IX_MedicalRequestProcedureChanges_IdempotencyKey");
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_MedicalRequestProcedureChanges_Details",
            "(\"ToStatus\" = 'Completed') = (\"CompletedAt\" IS NOT NULL) "
            + "AND (\"ToStatus\" = 'Waived') = (\"ReasonCode\" IS NOT NULL)"));
    }
}

/// <summary>The client's waive reasons (M4), a lookup like the reschedule reasons.</summary>
internal sealed class WaiveReasonConfiguration : IEntityTypeConfiguration<WaiveReason>
{
    public void Configure(EntityTypeBuilder<WaiveReason> builder)
    {
        builder.Property(r => r.Code).HasMaxLength(WaiveReason.CodeMaxLength);
        builder.Property(r => r.Name).HasMaxLength(WaiveReason.NameMaxLength);
        builder.HasIndex(r => new { r.ClientId, r.Code }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_WaiveReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'"));
    }
}

/// <summary>The client's reschedule reasons (S5), a lookup like the purposes.</summary>
internal sealed class RescheduleReasonConfiguration : IEntityTypeConfiguration<RescheduleReason>
{
    public void Configure(EntityTypeBuilder<RescheduleReason> builder)
    {
        builder.Property(r => r.Code).HasMaxLength(RescheduleReason.CodeMaxLength);
        builder.Property(r => r.Name).HasMaxLength(RescheduleReason.NameMaxLength);
        builder.HasIndex(r => new { r.ClientId, r.Code }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_RescheduleReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'"));
    }
}
