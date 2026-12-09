using ImmunoCare.Domain.Crew;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// The Fit-to-Work / Final stage (medical-request-detail.md, section 13). The request's new columns are configured with
// it (MedicalRequestConfiguration), the receiving team with the client (ClientConfiguration).

/// <summary>Why a crew member who isn't cleared leaves the process (F9), a client lookup.</summary>
internal sealed class DispositionReasonConfiguration : IEntityTypeConfiguration<DispositionReason>
{
    public void Configure(EntityTypeBuilder<DispositionReason> builder)
    {
        builder.Property(r => r.Code).HasMaxLength(DispositionReason.CodeMaxLength);
        builder.Property(r => r.Name).HasMaxLength(DispositionReason.NameMaxLength);
        builder.HasIndex(r => new { r.ClientId, r.Code }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_DispositionReasons_Code", "\"Code\" ~ '^[a-z0-9-]+$'"));
    }
}

/// <summary>
/// The documents a request needs before it is finalized (F4): for a purpose, a package, or both, each type once per
/// combination. Every reference includes the client, so a row can't point at another client's purpose or type.
/// </summary>
internal sealed class FinalDocumentRequirementConfiguration : IEntityTypeConfiguration<FinalDocumentRequirement>
{
    public void Configure(EntityTypeBuilder<FinalDocumentRequirement> builder)
    {
        builder.HasOne<MedicalRequestPurpose>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalPackage>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.PackageId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DocumentType>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.DocumentTypeId })
            .HasPrincipalKey(t => new { t.ClientId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.ClientId, r.PurposeId, r.PackageId, r.DocumentTypeId }).IsUnique().AreNullsDistinct(false);

        // A row belongs to a purpose or a package: a request needs the union of its purpose's and its package's rows.
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_FinalDocumentRequirements_Scope", "\"PurposeId\" IS NOT NULL OR \"PackageId\" IS NOT NULL"));
    }
}

/// <summary>
/// The crew member's clearance as finalized (F3): one row per request; one current (not superseded) row per crew
/// member and purpose. Ids, codes and dates only.
/// </summary>
internal sealed class CrewMedicalClearanceConfiguration : IEntityTypeConfiguration<CrewMedicalClearance>
{
    public void Configure(EntityTypeBuilder<CrewMedicalClearance> builder)
    {
        builder.HasOne<MedicalRequest>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CrewMember>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.CrewMemberId })
            .HasPrincipalKey(m => new { m.ClientId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalRequestPurpose>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.ClientId, c.MedicalRequestId }).IsUnique();
        builder.HasIndex(c => new { c.ClientId, c.CrewMemberId, c.PurposeId })
            .IsUnique()
            .HasFilter("NOT \"Superseded\"")
            .HasDatabaseName("IX_CrewMedicalClearances_Current");
        builder.Property(c => c.Superseded).HasDefaultValue(false);
        builder.ToTable(t =>
        {
            // F1: Pending isn't finalized; readiness follows the clearance and Expired is never stored; Valid Until
            // only for Cleared and Conditionally Cleared (as ClearanceRules).
            t.HasCheckConstraint(
                "CK_CrewMedicalClearances_Outcome",
                "(\"Clearance\" = 'Cleared' AND \"Readiness\" = 'ReadyForOnboarding' AND \"ValidUntil\" IS NOT NULL) "
                + "OR (\"Clearance\" = 'ConditionallyCleared' AND \"Readiness\" = 'ReadyWithRestrictions' AND \"ValidUntil\" IS NOT NULL) "
                + "OR (\"Clearance\" = 'NotCleared' AND \"Readiness\" = 'NotReady' AND \"ValidUntil\" IS NULL)");
        });
    }
}
