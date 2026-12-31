using ImmunoCare.Domain.Clinics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Clinic Management (docs/architecture/clinic-management.md, section 7).

internal sealed class ClinicContractConfiguration : IEntityTypeConfiguration<ClinicContract>
{
    public void Configure(EntityTypeBuilder<ClinicContract> builder)
    {
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.ClientId, c.ClinicId, c.Reference }).IsUnique();
        builder.HasIndex(c => new { c.ClientId, c.ClinicId, c.StartsOn });

        builder.Property(c => c.Reference).HasMaxLength(ClinicContract.ReferenceMaxLength);
        builder.Property(c => c.Notes).HasMaxLength(ClinicContract.NotesMaxLength);
        builder.Property(c => c.EndReason).HasMaxLength(ClinicContract.EndReasonMaxLength);
        builder.Ignore(c => c.LastDay);
        builder.Ignore(c => c.NeverBegan);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ClinicContracts_Reference", "length(btrim(\"Reference\")) > 0");
            t.HasCheckConstraint("CK_ClinicContracts_Dates", "\"StartsOn\" <= \"EndsOn\"");
            t.HasCheckConstraint(
                "CK_ClinicContracts_Ended",
                "(\"EndedOn\" IS NULL) = (\"EndReason\" IS NULL) "
                + "AND (\"EndedOn\" IS NULL OR (\"EndedOn\" >= \"StartsOn\" - 1 AND \"EndedOn\" < \"EndsOn\"))");
        });
    }
}

internal sealed class ClinicStatusChangeConfiguration : IEntityTypeConfiguration<ClinicStatusChange>
{
    public void Configure(EntityTypeBuilder<ClinicStatusChange> builder)
    {
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.ClientId, c.ClinicId, c.CreatedAt });
        builder.Property(c => c.Reason).HasMaxLength(ClinicStatusChange.ReasonMaxLength);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ClinicStatusChanges_Reason", "length(btrim(\"Reason\")) > 0");
            t.HasCheckConstraint(
                "CK_ClinicStatusChanges_Changed",
                "\"WasActive\" <> \"IsActive\" OR \"WasAccredited\" <> \"IsAccredited\"");
        });
    }
}

internal sealed class ClinicChangeKeyConfiguration : IEntityTypeConfiguration<ClinicChangeKey>
{
    public void Configure(EntityTypeBuilder<ClinicChangeKey> builder)
    {
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(k => new { k.ClientId, k.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(k => new { k.ClientId, k.Key }).IsUnique();
        builder.Property(k => k.Fingerprint).HasMaxLength(ClinicChangeKey.FingerprintLength);
    }
}
