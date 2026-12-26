using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Team Requests (medical-request-tracking.md, section 5). Every reference includes ClientId, so the database refuses a
// link to another client's row. Two indexes on expressions are in the RequestTracking migration, as EF can't describe
// them: one active link per pair in either direction, and the clinic reference without case.

internal sealed class RequestingUnitMemberConfiguration : IEntityTypeConfiguration<RequestingUnitMember>
{
    public void Configure(EntityTypeBuilder<RequestingUnitMember> builder)
    {
        builder.HasOne<RequestingUnit>().WithMany()
            .HasForeignKey(m => new { m.ClientId, m.RequestingUnitId })
            .HasPrincipalKey(u => new { u.ClientId, u.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesUser(m => new { m.ClientId, m.UserId });
        // A user's units, read by every scope; each once.
        builder.HasIndex(m => new { m.ClientId, m.UserId, m.RequestingUnitId }).IsUnique();
    }
}

internal sealed class MedicalRequestAssignmentConfiguration : IEntityTypeConfiguration<MedicalRequestAssignment>
{
    public void Configure(EntityTypeBuilder<MedicalRequestAssignment> builder)
    {
        builder.ReferencesRequest(a => new { a.ClientId, a.MedicalRequestId });
        builder.ReferencesUser(a => new { a.ClientId, a.AssigneeUserId });

        builder.HasIndex(a => new { a.ClientId, a.MedicalRequestId }).IsUnique()
            .HasFilter("\"EndedAt\" IS NULL")
            .HasDatabaseName("IX_MedicalRequestAssignments_Open");
        builder.HasIndex(a => new { a.ClientId, a.MedicalRequestId, a.AssignedAt });
        // What is assigned to a user now.
        builder.HasIndex(a => new { a.ClientId, a.AssigneeUserId, a.MedicalRequestId })
            .HasFilter("\"EndedAt\" IS NULL")
            .HasDatabaseName("IX_MedicalRequestAssignments_Assignee");
        builder.HasIndex(a => new { a.ClientId, a.IdempotencyKey }).IsUnique();
        builder.HasIndex(a => new { a.ClientId, a.EndedIdempotencyKey }).IsUnique().HasFilter("\"EndedIdempotencyKey\" IS NOT NULL");

        builder.Property(a => a.Note).HasMaxLength(MedicalRequestAssignment.NoteMaxLength);
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_MedicalRequestAssignments_Ended",
            "(\"EndedAt\" IS NULL) = (\"EndedBy\" IS NULL) AND (\"EndedAt\" IS NULL) = (\"EndedIdempotencyKey\" IS NULL) "
            + "AND (\"EndedAt\" IS NULL OR \"EndedAt\" >= \"AssignedAt\")"));
    }
}

internal sealed class MedicalRequestCrewReminderConfiguration : IEntityTypeConfiguration<MedicalRequestCrewReminder>
{
    public void Configure(EntityTypeBuilder<MedicalRequestCrewReminder> builder)
    {
        builder.ReferencesRequest(r => new { r.ClientId, r.MedicalRequestId });
        builder.ReferencesMessage(r => new { r.ClientId, r.MessageId });
        // The request's most recent reminder, for the 24-hour limit.
        builder.HasIndex(r => new { r.ClientId, r.MedicalRequestId, r.SentAt });
        builder.HasIndex(r => new { r.ClientId, r.IdempotencyKey }).IsUnique();
    }
}

internal sealed class MedicalRequestLinkConfiguration : IEntityTypeConfiguration<MedicalRequestLink>
{
    public void Configure(EntityTypeBuilder<MedicalRequestLink> builder)
    {
        builder.ReferencesRequest(l => new { l.ClientId, l.FromRequestId });
        builder.ReferencesRequest(l => new { l.ClientId, l.ToRequestId });
        builder.HasIndex(l => new { l.ClientId, l.IdempotencyKey }).IsUnique();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequestLinks_NotItself", "\"FromRequestId\" <> \"ToRequestId\"");
            t.HasCheckConstraint(
                "CK_MedicalRequestLinks_Removed",
                "(\"RemovedAt\" IS NULL) = (\"RemovedBy\" IS NULL) AND (\"RemovedAt\" IS NULL) = (\"RemovedIdempotencyKey\" IS NULL)");
        });
    }
}
