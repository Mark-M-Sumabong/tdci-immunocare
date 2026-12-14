using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

/// <summary>The client's cancel reasons (medical-request-actions.md, C3), a lookup like the reschedule reasons.</summary>
internal sealed class CancelReasonConfiguration : IEntityTypeConfiguration<CancelReason>
{
    public void Configure(EntityTypeBuilder<CancelReason> builder)
    {
        builder.Property(r => r.Code).HasMaxLength(CancelReason.CodeMaxLength);
        builder.Property(r => r.Name).HasMaxLength(CancelReason.NameMaxLength);
        builder.HasIndex(r => new { r.ClientId, r.Code }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_CancelReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'"));
    }
}

/// <summary>
/// The edits of a request's details while it waits for approval (E5): one row per edit that changed something,
/// append-only (the trigger is in the RequestActionsData migration).
/// </summary>
internal sealed class MedicalRequestDetailEditConfiguration : IEntityTypeConfiguration<MedicalRequestDetailEdit>
{
    public void Configure(EntityTypeBuilder<MedicalRequestDetailEdit> builder)
    {
        builder.ToTable("MedicalRequestDetailEdits");
        builder.Property(e => e.ChangedFields).HasMaxLength(MedicalRequestDetailEdit.ChangedFieldsMaxLength);
        builder.HasIndex(e => new { e.ClientId, e.MedicalRequestId, e.EditedAt });

        // One row per command: a reused key can't save a second edit.
        builder.HasIndex(e => new { e.ClientId, e.MedicalRequestId, e.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("IX_MedicalRequestDetailEdits_IdempotencyKey");
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_MedicalRequestDetailEdits_ChangedFields", "\"ChangedFields\" ~ '^[a-zA-Z]+(,[a-zA-Z]+)*$'"));
    }
}
