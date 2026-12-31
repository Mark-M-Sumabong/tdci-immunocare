using ImmunoCare.Domain.Crew;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Medical summaries (crew-medical-records.md, E4, E5 and E8). The runtime account can add summaries and their files but not
// change or delete them (DatabaseMigrator).

internal static class MedicalSummaryReferences
{
    public static void ReferencesSummary<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> clientAndSummaryId)
        where T : class =>
        builder.HasOne<MedicalSummary>().WithMany()
            .HasForeignKey(clientAndSummaryId)
            .HasPrincipalKey(s => new { s.ClientId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
}

internal sealed class MedicalSummaryConfiguration : IEntityTypeConfiguration<MedicalSummary>
{
    public void Configure(EntityTypeBuilder<MedicalSummary> builder)
    {
        builder.HasAlternateKey(s => new { s.ClientId, s.Id });
        builder.HasOne<CrewMember>().WithMany()
            .HasForeignKey(s => new { s.ClientId, s.CrewMemberId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesUser(s => new { s.ClientId, s.GeneratedBy });

        builder.HasIndex(s => new { s.ClientId, s.Number }).IsUnique();
        builder.HasIndex(s => new { s.ClientId, s.IdempotencyKey }).IsUnique();
        builder.HasIndex(s => new { s.ClientId, s.CrewMemberId, s.GeneratedAt });

        builder.Property(s => s.Number).HasMaxLength(SummaryNumber.MaxLength);
        builder.Property(s => s.VerificationCode).HasMaxLength(VerificationCode.Length).IsFixedLength();
        builder.Property(s => s.Notes).HasMaxLength(MedicalSummary.NotesMaxLength);
        builder.PrimitiveCollection(s => s.Sections).ElementType(e => e.HasConversion(typeof(string)));
        builder.Property(s => s.StatusSnapshot).HasColumnType("jsonb");
        builder.Property(s => s.ClinicalSnapshot).HasColumnType("jsonb");
        builder.ToTable(t => t.HasCheckConstraint("CK_MedicalSummaries_Period", "\"PeriodFrom\" <= \"PeriodTo\""));
    }
}

internal sealed class MedicalSummaryShareConfiguration : IEntityTypeConfiguration<MedicalSummaryShare>
{
    public void Configure(EntityTypeBuilder<MedicalSummaryShare> builder)
    {
        builder.ReferencesSummary(s => new { s.ClientId, s.MedicalSummaryId });
        builder.ReferencesUser(s => new { s.ClientId, s.UserId });
        builder.ReferencesUser(s => new { s.ClientId, s.SharedBy });
        builder.HasIndex(s => new { s.ClientId, s.MedicalSummaryId, s.UserId }).IsUnique();
    }
}

internal sealed class SummaryTemplateConfiguration : IEntityTypeConfiguration<SummaryTemplate>
{
    public void Configure(EntityTypeBuilder<SummaryTemplate> builder)
    {
        builder.ReferencesUser(t => new { t.ClientId, t.UserId });
        builder.HasIndex(t => new { t.ClientId, t.UserId, t.Name }).IsUnique();
        builder.Property(t => t.Name).HasMaxLength(SummaryTemplate.NameMaxLength);
        builder.PrimitiveCollection(t => t.Sections).ElementType(e => e.HasConversion(typeof(string)));
    }
}

internal sealed class CrewGeneratedDocumentConfiguration : IEntityTypeConfiguration<CrewGeneratedDocument>
{
    public void Configure(EntityTypeBuilder<CrewGeneratedDocument> builder)
    {
        builder.ReferencesSummary(d => new { d.ClientId, d.MedicalSummaryId });
        builder.ReferencesClearance(d => new { d.ClientId, d.DeploymentClearanceId });
        builder.HasIndex(d => new { d.ClientId, d.MedicalSummaryId, d.Level }).IsUnique();
        builder.HasIndex(d => new { d.ClientId, d.DeploymentClearanceId }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_CrewGeneratedDocuments_Subject", "num_nonnulls(\"MedicalSummaryId\", \"DeploymentClearanceId\") = 1"));
        builder.HasIndex(d => d.StorageKey).IsUnique();
        builder.Property(d => d.StorageKey).HasMaxLength(MedicalRequestAttachment.StorageKeyMaxLength);
        builder.Property(d => d.Sha256).HasMaxLength(MedicalRequestAttachment.Sha256Length).IsFixedLength();
    }
}
