using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Step 2 (Service & Coverage): docs/architecture/medical-request-draft.md, section 11.3. Every reference includes
// ClientId, so the database itself refuses a link to another client's row.

internal sealed class MedicalServiceTypeConfiguration : IEntityTypeConfiguration<MedicalServiceType>
{
    public void Configure(EntityTypeBuilder<MedicalServiceType> builder)
    {
        builder.HasAlternateKey(s => new { s.ClientId, s.Id });
        builder.Property(s => s.Code).HasMaxLength(MedicalServiceType.CodeMaxLength);
        builder.HasIndex(s => new { s.ClientId, s.Code }).IsUnique();
        builder.Property(s => s.Name).HasMaxLength(MedicalServiceType.NameMaxLength);
        builder.Property(s => s.Description).HasMaxLength(MedicalServiceType.DescriptionMaxLength);
        builder.ToTable(t => t.HasCheckConstraint("CK_MedicalServiceTypes_Code", "\"Code\" ~ '^[A-Z0-9-]+$'"));
    }
}

internal sealed class MedicalPackageConfiguration : IEntityTypeConfiguration<MedicalPackage>
{
    public void Configure(EntityTypeBuilder<MedicalPackage> builder)
    {
        builder.HasAlternateKey(p => new { p.ClientId, p.Id });
        builder.Property(p => p.Code).HasMaxLength(MedicalPackage.CodeMaxLength);
        builder.HasIndex(p => new { p.ClientId, p.Code }).IsUnique();
        builder.Property(p => p.Name).HasMaxLength(MedicalPackage.NameMaxLength);
        builder.Property(p => p.Description).HasMaxLength(MedicalPackage.DescriptionMaxLength);
        // Optional: a package for any purpose has none (PostgreSQL skips the check while it is null).
        builder.HasOne<MedicalRequestPurpose>().WithMany()
            .HasForeignKey(p => new { p.ClientId, p.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(p => p.ServiceTypes).WithOne()
            .HasForeignKey(s => new { s.ClientId, s.PackageId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(p => p.Inclusions).WithOne()
            .HasForeignKey(i => new { i.ClientId, i.PackageId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalPackages_Code", "\"Code\" ~ '^[A-Z0-9-]+$'");
            // Step 3: the typical turnaround behind the turnaround-after-target warning (section 12.7).
            t.HasCheckConstraint(
                "CK_MedicalPackages_TypicalTurnaroundWorkingDays",
                $"\"TypicalTurnaroundWorkingDays\" IS NULL OR \"TypicalTurnaroundWorkingDays\" BETWEEN "
                + $"{MedicalPackage.MinTurnaroundWorkingDays} AND {MedicalPackage.MaxTurnaroundWorkingDays}");
        });
    }
}

internal sealed class MedicalPackageServiceTypeConfiguration : IEntityTypeConfiguration<MedicalPackageServiceType>
{
    public void Configure(EntityTypeBuilder<MedicalPackageServiceType> builder)
    {
        builder.HasIndex(s => new { s.ClientId, s.PackageId, s.ServiceTypeId }).IsUnique();
        builder.HasOne<MedicalServiceType>().WithMany()
            .HasForeignKey(s => new { s.ClientId, s.ServiceTypeId })
            .HasPrincipalKey(s => new { s.ClientId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MedicalPackageInclusionConfiguration : IEntityTypeConfiguration<MedicalPackageInclusion>
{
    public void Configure(EntityTypeBuilder<MedicalPackageInclusion> builder)
    {
        builder.Property(i => i.Name).HasMaxLength(MedicalPackageInclusion.NameMaxLength);
        builder.HasIndex(i => new { i.ClientId, i.PackageId, i.SortOrder });
        // Clinic Scheduled (S4): existing rows get Examination; the migration sets the standard package's by name.
        builder.Property(i => i.Kind).HasDefaultValue(ProcedureKind.Examination).HasSentinel(ProcedureKind.Examination);
    }
}

internal sealed class MedicalRequestServiceConfiguration : IEntityTypeConfiguration<MedicalRequestService>
{
    public void Configure(EntityTypeBuilder<MedicalRequestService> builder)
    {
        builder.ToTable("MedicalRequestServices");
        builder.Property(s => s.OtherText).HasMaxLength(MedicalRequestService.OtherTextMaxLength);
        builder.HasIndex(s => new { s.ClientId, s.MedicalRequestId, s.ServiceTypeId }).IsUnique();
        builder.HasOne<MedicalServiceType>().WithMany()
            .HasForeignKey(s => new { s.ClientId, s.ServiceTypeId })
            .HasPrincipalKey(s => new { s.ClientId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CoveragePolicyConfiguration : IEntityTypeConfiguration<CoveragePolicy>
{
    public void Configure(EntityTypeBuilder<CoveragePolicy> builder)
    {
        builder.HasOne<MedicalRequestPurpose>().WithMany()
            .HasForeignKey(p => new { p.ClientId, p.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        // At most one active policy per client and purpose, and one active client default (PurposeId null).
        builder.HasIndex(p => new { p.ClientId, p.PurposeId }).IsUnique()
            .HasFilter("\"IsActive\" AND \"PurposeId\" IS NOT NULL")
            .HasDatabaseName("IX_CoveragePolicies_ActivePerPurpose");
        builder.HasIndex(p => p.ClientId).IsUnique()
            .HasFilter("\"IsActive\" AND \"PurposeId\" IS NULL")
            .HasDatabaseName("IX_CoveragePolicies_ActiveClientDefault");
        // The Cost & Coverage tab's terms (medical-request-cost-tab.md, C3, E4): the migration names existing rows after
        // their type, at version 1, with no limit, so nothing changes for them.
        builder.Property(p => p.Name).HasMaxLength(CoveragePolicy.NameMaxLength);
        builder.Property(p => p.Version).HasDefaultValue(1).HasSentinel(0);
        builder.Property(p => p.LimitPerRequest).IsMoney();
        builder.Property(p => p.Currency).IsCurrency();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "CK_CoveragePolicies_CompanySharePercent",
                "(\"CoverageType\" = 'PartiallyCovered') = (\"CompanySharePercent\" IS NOT NULL) "
                + "AND (\"CompanySharePercent\" IS NULL OR \"CompanySharePercent\" BETWEEN 1 AND 99)");
            t.HasCheckConstraint("CK_CoveragePolicies_Name", "length(btrim(\"Name\")) > 0");
            t.HasCheckConstraint("CK_CoveragePolicies_Version", "\"Version\" >= 1");
            t.HasCheckConstraint("CK_CoveragePolicies_Limit", "\"LimitPerRequest\" IS NULL OR \"LimitPerRequest\" >= 0");
            t.HasCheckConstraint("CK_CoveragePolicies_Currency", Money.CurrencyCheck());
        });
    }
}
