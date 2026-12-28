using ImmunoCare.Domain.Clients;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

/// <summary>Step 5: the status history (section 14.11). Append-only: a trigger refuses updates and deletes.</summary>
internal sealed class MedicalRequestStatusChangeConfiguration : IEntityTypeConfiguration<MedicalRequestStatusChange>
{
    public void Configure(EntityTypeBuilder<MedicalRequestStatusChange> builder)
    {
        builder.ToTable("MedicalRequestStatusHistory", t =>
            t.HasCheckConstraint("CK_MedicalRequestStatusHistory_Change", "\"FromStatus\" IS NULL OR \"FromStatus\" <> \"ToStatus\""));
        builder.Property(h => h.Note).HasMaxLength(MedicalRequestStatusChange.NoteMaxLength);
        // The request's timeline, oldest first. The reference to the request is configured on MedicalRequest.
        builder.HasIndex(h => new { h.ClientId, h.MedicalRequestId, h.ChangedAt });
        // A decision's idempotency key (medical-request-detail.md, A1): one transition per key on a request.
        builder.HasIndex(h => new { h.ClientId, h.MedicalRequestId, h.IdempotencyKey })
            .IsUnique()
            .HasFilter("\"IdempotencyKey\" IS NOT NULL")
            .HasDatabaseName("IX_MedicalRequestStatusHistory_IdempotencyKey");
        // The Approvals queue (medical-request-actions.md, section 23): how and when each new request was decided. Chosen by
        // measurement; without it every count of the Approved and Rejected tabs reads the whole history.
        builder.HasIndex(h => new { h.ClientId, h.MedicalRequestId, h.ToStatus, h.ChangedAt })
            .HasFilter("\"FromStatus\" = 'PendingApproval'")
            .HasDatabaseName("IX_MedicalRequestStatusHistory_Decisions");
    }
}

/// <summary>Step 5: the outbox (section 14.7). Not client-filtered: a dispatcher reads every client's messages.</summary>
internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.Property(m => m.Type).HasMaxLength(OutboxMessage.TypeMaxLength);
        builder.Property(m => m.Payload).HasColumnType("jsonb");
        builder.Property(m => m.LastError).HasMaxLength(OutboxMessage.LastErrorMaxLength);
        builder.HasOne<Client>().WithMany().HasForeignKey(m => m.ClientId).OnDelete(DeleteBehavior.Restrict);
        // What a dispatcher reads: the messages still waiting, oldest first.
        builder.HasIndex(m => m.OccurredAt).HasFilter("\"ProcessedAt\" IS NULL").HasDatabaseName("IX_OutboxMessages_Pending");
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_OutboxMessages_PayloadVersion", "\"PayloadVersion\" >= 1");
            t.HasCheckConstraint("CK_OutboxMessages_Attempts", "\"Attempts\" >= 0");
            t.HasCheckConstraint("CK_OutboxMessages_Finished", "(\"ProcessedAt\" IS NULL) = (\"Outcome\" IS NULL)");
        });
    }
}
