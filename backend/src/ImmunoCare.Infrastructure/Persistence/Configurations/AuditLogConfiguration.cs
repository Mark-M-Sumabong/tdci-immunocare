using ImmunoCare.Domain.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

/// <summary>
/// The two log tables. No foreign keys on purpose: entries must outlive the records and users they
/// mention, and must never block a change elsewhere. Both are append-only (trigger in the migration).
/// </summary>
internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.Property(a => a.Action).HasMaxLength(10);
        builder.Property(a => a.EntityType).HasMaxLength(60);
        builder.Property(a => a.Changes).HasColumnType("jsonb");
        builder.Property(a => a.TraceId).HasMaxLength(32);
        builder.HasIndex(a => new { a.ClientId, a.Id });
        builder.HasIndex(a => new { a.ClientId, a.EntityType, a.EntityId });
        builder.HasIndex(a => new { a.ClientId, a.UserId });
        builder.HasIndex(a => a.OccurredAt);
        builder.ToTable(t => t.HasCheckConstraint("CK_AuditLogs_Action", "\"Action\" IN ('Insert', 'Update', 'Delete')"));
    }
}

internal sealed class AccessLogConfiguration : IEntityTypeConfiguration<AccessLog>
{
    public void Configure(EntityTypeBuilder<AccessLog> builder)
    {
        builder.Property(a => a.Event).HasMaxLength(60);
        builder.Property(a => a.SubjectType).HasMaxLength(60);
        builder.Property(a => a.Detail).HasMaxLength(300);
        builder.Property(a => a.IpAddress).HasMaxLength(45);
        builder.Property(a => a.TraceId).HasMaxLength(32);
        builder.HasIndex(a => new { a.ClientId, a.Id });
        builder.HasIndex(a => new { a.ClientId, a.UserId });
        builder.HasIndex(a => new { a.ClientId, a.Event });
        // "Has this user viewed this request in the last 30 minutes?" (medical-request-detail.md, decision 7).
        builder.HasIndex(a => new { a.ClientId, a.UserId, a.Event, a.OccurredAt });
        // "Who saw crew member X?" over a large log: a GIN index serves array containment (SubjectIds @> ARRAY[X]).
        builder.HasIndex(a => a.SubjectIds).HasMethod("gin");
        builder.HasIndex(a => a.OccurredAt);
    }
}
