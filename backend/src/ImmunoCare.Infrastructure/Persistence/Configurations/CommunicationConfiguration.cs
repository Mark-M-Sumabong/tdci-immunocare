using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// The Notes & Communication tab's tables (medical-request-audit-communication.md, B1). Every reference includes ClientId,
// so the database refuses a link to another client's row. A contact participant's id has no foreign key: it points at
// ClinicContacts or CrewMembers by its kind, and the store checks it (ContactAllowedAsync).

internal static class CommunicationReferences
{
    public static void ReferencesRequest<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> clientAndRequestId)
        where T : class =>
        builder.HasOne<MedicalRequest>().WithMany()
            .HasForeignKey(clientAndRequestId)
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);

    public static void ReferencesUser<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> clientAndUserId)
        where T : class =>
        builder.HasOne<User>().WithMany()
            .HasForeignKey(clientAndUserId)
            .HasPrincipalKey(u => new { u.ClientId, u.Id })
            .OnDelete(DeleteBehavior.Restrict);

    public static void ReferencesThread<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> clientAndThreadId)
        where T : class =>
        builder.HasOne<CommunicationThread>().WithMany()
            .HasForeignKey(clientAndThreadId)
            .HasPrincipalKey(t => new { t.ClientId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);

    public static void ReferencesMessage<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> clientAndMessageId)
        where T : class =>
        builder.HasOne<CommunicationMessage>().WithMany()
            .HasForeignKey(clientAndMessageId)
            .HasPrincipalKey(m => new { m.ClientId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);

    /// <summary>A one-per-client idempotency key: a retry of the same command finds the first row (and a race loses here).</summary>
    public static void HasIdempotencyKey<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> clientAndKey, string table)
        where T : class =>
        builder.HasIndex(clientAndKey).IsUnique()
            .HasFilter("\"IdempotencyKey\" IS NOT NULL")
            .HasDatabaseName($"IX_{table}_IdempotencyKey");
}

/// <summary>E7: a clinic's people. Unique by name within the clinic; made inactive rather than deleted.</summary>
internal sealed class ClinicContactConfiguration : IEntityTypeConfiguration<ClinicContact>
{
    public void Configure(EntityTypeBuilder<ClinicContact> builder)
    {
        builder.HasAlternateKey(c => new { c.ClientId, c.Id });
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.ClientId, c.ClinicId, c.Name }).IsUnique();

        builder.Property(c => c.Name).HasMaxLength(ClinicContact.NameMaxLength);
        builder.Property(c => c.Title).HasMaxLength(ClinicContact.TitleMaxLength);
        builder.Property(c => c.Email).HasMaxLength(Clinic.EmailMaxLength);
        builder.Property(c => c.Phone).HasMaxLength(Clinic.PhoneMaxLength);
        builder.Property(c => c.IsActive).HasDefaultValue(true);
        builder.ToTable(t => t.HasCheckConstraint("CK_ClinicContacts_Name", "length(btrim(\"Name\")) > 0"));
    }
}

internal sealed class CommunicationThreadConfiguration : IEntityTypeConfiguration<CommunicationThread>
{
    public void Configure(EntityTypeBuilder<CommunicationThread> builder)
    {
        builder.HasAlternateKey(t => new { t.ClientId, t.Id });
        builder.ReferencesRequest(t => new { t.ClientId, t.MedicalRequestId });
        builder.HasIndex(t => new { t.ClientId, t.MedicalRequestId, t.CreatedAt });
        builder.HasIdempotencyKey(t => new { t.ClientId, t.IdempotencyKey }, "CommunicationThreads");

        builder.Property(t => t.Subject).HasMaxLength(CommunicationThread.SubjectMaxLength);
        builder.Property(t => t.Kind).HasDefaultValue(ThreadKind.General);
        builder.Property(t => t.Version).IsRowVersion();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_CommunicationThreads_Subject", "length(btrim(\"Subject\")) > 0");
            t.HasCheckConstraint(
                "CK_CommunicationThreads_Closed",
                "(\"Status\" = 'Closed') = (\"ClosedAt\" IS NOT NULL) AND (\"ClosedAt\" IS NULL) = (\"ClosedBy\" IS NULL)");
        });
    }
}

internal sealed class CommunicationParticipantConfiguration : IEntityTypeConfiguration<CommunicationParticipant>
{
    public void Configure(EntityTypeBuilder<CommunicationParticipant> builder)
    {
        builder.ReferencesThread(p => new { p.ClientId, p.ThreadId });
        builder.ReferencesUser(p => new { p.ClientId, p.UserId });

        // Each person once per thread; and a user's threads.
        builder.HasIndex(p => new { p.ClientId, p.ThreadId, p.UserId }).IsUnique()
            .HasFilter("\"UserId\" IS NOT NULL")
            .HasDatabaseName("IX_CommunicationParticipants_User");
        builder.HasIndex(p => new { p.ClientId, p.ThreadId, p.Kind, p.ContactId }).IsUnique()
            .HasFilter("\"ContactId\" IS NOT NULL")
            .HasDatabaseName("IX_CommunicationParticipants_Contact");
        builder.HasIndex(p => new { p.ClientId, p.UserId });

        builder.ToTable(t => t.HasCheckConstraint(
            "CK_CommunicationParticipants_Kind",
            "(\"Kind\" = 'User') = (\"UserId\" IS NOT NULL) AND (\"Kind\" = 'User') = (\"ContactId\" IS NULL)"));
    }
}

internal sealed class CommunicationMessageConfiguration : IEntityTypeConfiguration<CommunicationMessage>
{
    public void Configure(EntityTypeBuilder<CommunicationMessage> builder)
    {
        builder.HasAlternateKey(m => new { m.ClientId, m.Id });
        builder.ReferencesThread(m => new { m.ClientId, m.ThreadId });
        builder.ReferencesUser(m => new { m.ClientId, m.ActorUserId });

        // A thread's page (by id, B7's "after") and its time order.
        builder.HasIndex(m => new { m.ClientId, m.ThreadId, m.Id });
        builder.HasIndex(m => new { m.ClientId, m.ThreadId, m.CreatedAt });
        builder.HasIdempotencyKey(m => new { m.ClientId, m.IdempotencyKey }, "CommunicationMessages");

        builder.Property(m => m.Body).HasMaxLength(CommunicationMessage.BodyMaxLength);
        builder.Property(m => m.Version).IsRowVersion();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_CommunicationMessages_Body", "length(btrim(\"Body\")) > 0");
            t.HasCheckConstraint("CK_CommunicationMessages_OnBehalfOf", "(\"OnBehalfOfKind\" IS NULL) = (\"OnBehalfOfId\" IS NULL)");

            // A recorded message has a received time and an outside source; a posted one neither.
            t.HasCheckConstraint(
                "CK_CommunicationMessages_Recorded",
                "(\"OnBehalfOfKind\" IS NOT NULL) = (\"ReceivedAt\" IS NOT NULL)"
                + " AND (\"OnBehalfOfKind\" IS NOT NULL) = (\"Source\" IN ('Email', 'Phone', 'InPerson'))");
            t.HasCheckConstraint("CK_CommunicationMessages_Retracted", "(\"RetractedAt\" IS NULL) = (\"RetractedBy\" IS NULL)");
        });
    }
}

/// <summary>Append-only: the trigger is in the Communication migration.</summary>
internal sealed class CommunicationMessageRevisionConfiguration : IEntityTypeConfiguration<CommunicationMessageRevision>
{
    public void Configure(EntityTypeBuilder<CommunicationMessageRevision> builder)
    {
        builder.ReferencesMessage(r => new { r.ClientId, r.MessageId });
        builder.HasIndex(r => new { r.ClientId, r.MessageId });
        builder.Property(r => r.Body).HasMaxLength(CommunicationMessage.BodyMaxLength);
    }
}

internal sealed class CommunicationMessageAttachmentConfiguration : IEntityTypeConfiguration<CommunicationMessageAttachment>
{
    public void Configure(EntityTypeBuilder<CommunicationMessageAttachment> builder)
    {
        builder.ReferencesMessage(a => new { a.ClientId, a.MessageId });

        // The request's own file only, and on one message only.
        builder.HasOne<MedicalRequestAttachment>().WithMany()
            .HasForeignKey(a => new { a.ClientId, a.MedicalRequestId, a.AttachmentId })
            .HasPrincipalKey(a => new { a.ClientId, a.MedicalRequestId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesRequest(a => new { a.ClientId, a.MedicalRequestId });
        builder.HasIndex(a => new { a.ClientId, a.AttachmentId }).IsUnique();
        builder.HasIndex(a => new { a.ClientId, a.MessageId });
    }
}

internal sealed class CommunicationMentionConfiguration : IEntityTypeConfiguration<CommunicationMention>
{
    public void Configure(EntityTypeBuilder<CommunicationMention> builder)
    {
        builder.ReferencesMessage(m => new { m.ClientId, m.MessageId });
        builder.ReferencesUser(m => new { m.ClientId, m.UserId });
        builder.HasIndex(m => new { m.ClientId, m.MessageId, m.UserId }).IsUnique();
        builder.HasIndex(m => new { m.ClientId, m.UserId });
    }
}

internal sealed class CommunicationNoteItemConfiguration : IEntityTypeConfiguration<CommunicationNoteItem>
{
    public void Configure(EntityTypeBuilder<CommunicationNoteItem> builder)
    {
        builder.ReferencesRequest(i => new { i.ClientId, i.MedicalRequestId });
        builder.ReferencesMessage(i => new { i.ClientId, i.SourceMessageId });
        builder.ReferencesUser(i => new { i.ClientId, i.AssigneeUserId });
        builder.HasIndex(i => new { i.ClientId, i.MedicalRequestId, i.Kind, i.CreatedAt });
        builder.HasIdempotencyKey(i => new { i.ClientId, i.IdempotencyKey }, "CommunicationNoteItems");

        builder.Property(i => i.Text).HasMaxLength(CommunicationNoteItem.TextMaxLength);
        builder.Property(i => i.Version).IsRowVersion();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_CommunicationNoteItems_Text", "length(btrim(\"Text\")) > 0");

            // Only actions have an assignee, a due date and a done state.
            t.HasCheckConstraint(
                "CK_CommunicationNoteItems_Action",
                "\"Kind\" = 'Action' OR (\"AssigneeUserId\" IS NULL AND \"DueDate\" IS NULL AND \"DoneAt\" IS NULL)");
            t.HasCheckConstraint("CK_CommunicationNoteItems_Done", "(\"DoneAt\" IS NULL) = (\"DoneBy\" IS NULL)");
        });
    }
}

internal sealed class CommunicationReadConfiguration : IEntityTypeConfiguration<CommunicationRead>
{
    public void Configure(EntityTypeBuilder<CommunicationRead> builder)
    {
        builder.ReferencesThread(r => new { r.ClientId, r.ThreadId });
        builder.ReferencesUser(r => new { r.ClientId, r.UserId });
        builder.ReferencesMessage(r => new { r.ClientId, r.LastReadMessageId });

        // One marker per user per thread; the unread count's lookup (user + thread).
        builder.HasIndex(r => new { r.ClientId, r.UserId, r.ThreadId }).IsUnique();
    }
}

internal sealed class InAppNotificationConfiguration : IEntityTypeConfiguration<InAppNotification>
{
    public void Configure(EntityTypeBuilder<InAppNotification> builder)
    {
        builder.ReferencesUser(n => new { n.ClientId, n.UserId });
        builder.ReferencesRequest(n => new { n.ClientId, n.MedicalRequestId });
        builder.ReferencesThread(n => new { n.ClientId, n.ThreadId });
        builder.ReferencesMessage(n => new { n.ClientId, n.MessageId });

        builder.ReferencesChangeRequest(n => new { n.ClientId, n.ChangeRequestId });
        builder.HasOne<RecordUpdateRequest>().WithMany()
            .HasForeignKey(n => new { n.ClientId, n.RecordUpdateRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesSummary(n => new { n.ClientId, n.MedicalSummaryId });
        builder.HasOne<RecordUpdate>().WithMany()
            .HasForeignKey(n => new { n.ClientId, n.RecordUpdateId })
            .HasPrincipalKey(u => new { u.ClientId, u.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesClearance(n => new { n.ClientId, n.DeploymentClearanceId });
        builder.HasOne<ReviewTask>().WithMany()
            .HasForeignKey(n => new { n.ClientId, n.ReviewTaskId })
            .HasPrincipalKey(t => new { t.ClientId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ComplianceShare>().WithMany()
            .HasForeignKey(n => new { n.ClientId, n.ComplianceShareId })
            .HasPrincipalKey(s => new { s.ClientId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_InAppNotifications_Subject",
            "num_nonnulls(\"MedicalRequestId\", \"RecordUpdateRequestId\", \"MedicalSummaryId\", \"RecordUpdateId\", \"DeploymentClearanceId\", \"ReviewTaskId\", \"ComplianceShareId\") = 1"));

        // The dispatcher's notices: from a message of the same client, and one per user and message (outbox-dispatcher.md).
        builder.HasOne<OutboxMessage>().WithMany()
            .HasForeignKey(n => new { n.ClientId, n.OutboxMessageId })
            .HasPrincipalKey(m => new { m.ClientId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(n => new { n.ClientId, n.OutboxMessageId, n.UserId })
            .IsUnique()
            .HasFilter("\"OutboxMessageId\" IS NOT NULL");

        // A user's notifications on a request, and their unread ones.
        builder.HasIndex(n => new { n.ClientId, n.UserId, n.MedicalRequestId, n.CreatedAt });
        builder.HasIndex(n => new { n.ClientId, n.UserId, n.CreatedAt })
            .HasFilter("\"ReadAt\" IS NULL")
            .HasDatabaseName("IX_InAppNotifications_Unread");
    }
}
