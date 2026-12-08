using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// The Clinic Scheduled stage (medical-request-detail.md, section 10.6).

/// <summary>A request's procedures, copied from its package at confirmation (S4).</summary>
internal sealed class MedicalRequestProcedureConfiguration : IEntityTypeConfiguration<MedicalRequestProcedure>
{
    public void Configure(EntityTypeBuilder<MedicalRequestProcedure> builder)
    {
        builder.ToTable("MedicalRequestProcedures");
        builder.Property(p => p.Name).HasMaxLength(MedicalRequestProcedure.NameMaxLength);
        builder.HasIndex(p => new { p.ClientId, p.MedicalRequestId, p.SortOrder });
        builder.ToTable(t => t.HasCheckConstraint("CK_MedicalRequestProcedures_Name", "length(btrim(\"Name\")) > 0"));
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
