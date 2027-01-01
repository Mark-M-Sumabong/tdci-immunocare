using ImmunoCare.Domain.CrewRecords;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Scheduled reviews and shared compliance reports (crew-medical-records.md, H3).

internal sealed class ReviewTaskConfiguration : IEntityTypeConfiguration<ReviewTask>
{
    public void Configure(EntityTypeBuilder<ReviewTask> builder)
    {
        builder.HasAlternateKey(t => new { t.ClientId, t.Id });
        builder.ReferencesUser(t => new { t.ClientId, t.ScheduledBy });
        builder.ReferencesUser(t => new { t.ClientId, t.ClosedBy });
        builder.HasIndex(t => new { t.ClientId, t.IdempotencyKey }).IsUnique();
        builder.HasIndex(t => new { t.ClientId, t.Type, t.Status, t.DueOn });
        builder.Property(t => t.Scope).HasColumnType("jsonb");
        builder.Property(t => t.Notes).HasMaxLength(ReviewTask.NotesMaxLength);
        builder.Property(t => t.Version).IsRowVersion();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ReviewTasks_Reviewers", "cardinality(\"ReviewerIds\") BETWEEN 1 AND 10");
            t.HasCheckConstraint("CK_ReviewTasks_Closed", "(\"Status\" = 'Open') = (\"ClosedAt\" IS NULL) AND (\"ClosedAt\" IS NULL) = (\"ClosedBy\" IS NULL)");
        });
    }
}

internal sealed class ComplianceShareConfiguration : IEntityTypeConfiguration<ComplianceShare>
{
    public void Configure(EntityTypeBuilder<ComplianceShare> builder)
    {
        builder.HasAlternateKey(s => new { s.ClientId, s.Id });
        builder.ReferencesUser(s => new { s.ClientId, s.SharedBy });
        builder.Property(s => s.Scope).HasColumnType("jsonb");
        builder.ToTable(t => t.HasCheckConstraint("CK_ComplianceShares_Users", "cardinality(\"UserIds\") BETWEEN 1 AND 20"));
    }
}
