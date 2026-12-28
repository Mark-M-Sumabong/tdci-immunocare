using ImmunoCare.Domain.Approvals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Clarifications (medical-request-actions.md, Part 3, decision 5). Every reference includes ClientId, so the database
// refuses a link to another client's row.

internal sealed class RequestClarificationConfiguration : IEntityTypeConfiguration<RequestClarification>
{
    public void Configure(EntityTypeBuilder<RequestClarification> builder)
    {
        builder.HasAlternateKey(c => new { c.ClientId, c.Id });
        builder.ReferencesRequest(c => new { c.ClientId, c.MedicalRequestId });
        builder.ReferencesUser(c => new { c.ClientId, c.RequestedBy });
        builder.ReferencesUser(c => new { c.ClientId, c.AnsweredBy });
        builder.ReferencesUser(c => new { c.ClientId, c.EndedBy });
        builder.ReferencesThread(c => new { c.ClientId, c.ThreadId });
        builder.ReferencesMessage(c => new { c.ClientId, c.MessageId });
        builder.ReferencesMessage(c => new { c.ClientId, c.AnswerMessageId });

        // The backstops of the row lock: one open per request, one draft per writer.
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId }).IsUnique()
            .HasFilter("\"Status\" = 'Open'")
            .HasDatabaseName("IX_RequestClarifications_OneOpen");
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.RequestedBy }).IsUnique()
            .HasFilter("\"Status\" = 'Draft'")
            .HasDatabaseName("IX_RequestClarifications_OneDraft");

        // A request's rounds; and the tabs, which read what is active.
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.SentAt });
        builder.HasIndex(c => new { c.ClientId, c.Status })
            .HasFilter("\"Status\" IN ('Draft', 'Open', 'Answered')")
            .HasDatabaseName("IX_RequestClarifications_Active");

        // A retry finds its row under the request's lock.
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId, c.IdempotencyKey }).IsUnique()
            .HasFilter("\"IdempotencyKey\" IS NOT NULL")
            .HasDatabaseName("IX_RequestClarifications_IdempotencyKey");

        builder.Property(c => c.ReasonCode).HasMaxLength(ChangeReason.CodeMaxLength);
        builder.Property(c => c.DraftMessage).HasMaxLength(RequestClarification.MessageMaxLength);
        builder.Property(c => c.Version).IsRowVersion();
        builder.Ignore(c => c.ResumedAt);

        builder.HasMany(c => c.Recipients).WithOne()
            .HasForeignKey(r => new { r.ClientId, r.ClarificationId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "CK_RequestClarifications_Sent",
                "(\"Status\" = 'Draft') = (\"SentAt\" IS NULL) AND (\"SentAt\" IS NULL) = (\"DueAt\" IS NULL)"
                + " AND (\"SentAt\" IS NULL) = (\"ThreadId\" IS NULL) AND (\"SentAt\" IS NULL) = (\"MessageId\" IS NULL)"
                + " AND (\"SentAt\" IS NULL) = (\"Round\" = 0) AND (\"SentAt\" IS NULL OR \"ReasonCode\" IS NOT NULL)");
            t.HasCheckConstraint("CK_RequestClarifications_DraftMessage", "\"Status\" = 'Draft' OR \"DraftMessage\" IS NULL");
            t.HasCheckConstraint(
                "CK_RequestClarifications_Answered",
                "(\"AnsweredAt\" IS NULL) = (\"AnsweredBy\" IS NULL) AND (\"Status\" <> 'Answered' OR \"AnsweredAt\" IS NOT NULL)"
                + " AND (\"Status\" NOT IN ('Draft', 'Open', 'Withdrawn') OR \"AnsweredAt\" IS NULL)"
                + " AND (\"AnsweredAt\" IS NULL OR \"AnswerMessageId\" IS NOT NULL OR \"AnsweredWithRevision\")");
            t.HasCheckConstraint(
                "CK_RequestClarifications_Ended",
                "(\"Status\" IN ('Closed', 'Withdrawn')) = (\"EndedAt\" IS NOT NULL) AND (\"Status\" = 'Closed') = (\"EndReason\" IS NOT NULL)");
        });
    }
}

internal sealed class RequestClarificationRecipientConfiguration : IEntityTypeConfiguration<RequestClarificationRecipient>
{
    public void Configure(EntityTypeBuilder<RequestClarificationRecipient> builder)
    {
        builder.ReferencesUser(r => new { r.ClientId, r.UserId });
        builder.HasIndex(r => new { r.ClientId, r.ClarificationId, r.UserId }).IsUnique();

        // What was sent to a user (X-20).
        builder.HasIndex(r => new { r.ClientId, r.UserId });
    }
}
