using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// The Cost & Coverage tab's tables (medical-request-cost-tab.md, C1–C5). Money is numeric(18,2) with a three-letter
// currency, never floating point. Every reference includes ClientId, so the database refuses a link to another
// client's row.

internal static class Money
{
    public const int Precision = 18;
    public const int Scale = 2;

    public static PropertyBuilder<decimal> IsMoney(this PropertyBuilder<decimal> property) => property.HasPrecision(Precision, Scale);

    public static PropertyBuilder<decimal?> IsMoney(this PropertyBuilder<decimal?> property) => property.HasPrecision(Precision, Scale);

    public static PropertyBuilder<string> IsCurrency(this PropertyBuilder<string> property) =>
        property.HasMaxLength(Currencies.CodeLength).IsFixedLength().HasDefaultValue(Currencies.Php);

    /// <summary>Three capital letters (ISO 4217's form).</summary>
    public static string CurrencyCheck(string column = "Currency") => $"\"{column}\" ~ '^[A-Z]{{3}}$'";
}

/// <summary>
/// One version of a priced item. Versions of an item code never overlap: checked by the writers
/// (<c>ClinicPriceLists.Conflicts</c>), with two indexes as the database's part: one version number once, one open version.
/// </summary>
internal sealed class ClinicPriceListItemConfiguration : IEntityTypeConfiguration<ClinicPriceListItem>
{
    public void Configure(EntityTypeBuilder<ClinicPriceListItem> builder)
    {
        builder.HasAlternateKey(i => new { i.ClientId, i.Id });
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(i => new { i.ClientId, i.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalPackage>().WithMany()
            .HasForeignKey(i => new { i.ClientId, i.PackageId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalPackageInclusion>().WithMany()
            .HasForeignKey(i => new { i.ClientId, i.InclusionId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(i => i.CoveredInclusions).WithOne()
            .HasForeignKey(c => new { c.ClientId, c.PriceListItemId })
            .HasPrincipalKey(i => new { i.ClientId, i.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(i => new { i.ClientId, i.ClinicId, i.ItemCode, i.Version }).IsUnique();
        builder.HasIndex(i => new { i.ClientId, i.ClinicId, i.ItemCode }).IsUnique()
            .HasFilter("\"EffectiveTo\" IS NULL")
            .HasDatabaseName("IX_ClinicPriceListItems_OpenVersion");
        builder.HasIndex(i => new { i.ClientId, i.ClinicId, i.PackageId });

        builder.Property(i => i.ItemCode).HasMaxLength(ClinicPriceListItem.CodeMaxLength);
        builder.Property(i => i.ItemName).HasMaxLength(ClinicPriceListItem.NameMaxLength);
        builder.Property(i => i.Price).IsMoney();
        builder.Property(i => i.Currency).IsCurrency();

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ClinicPriceListItems_Price", "\"Price\" >= 0");
            t.HasCheckConstraint("CK_ClinicPriceListItems_Currency", Money.CurrencyCheck());
            t.HasCheckConstraint("CK_ClinicPriceListItems_Dates", "\"EffectiveTo\" IS NULL OR \"EffectiveTo\" > \"EffectiveFrom\"");
            t.HasCheckConstraint("CK_ClinicPriceListItems_Version", "\"Version\" >= 1");
            t.HasCheckConstraint(
                "CK_ClinicPriceListItems_Kind",
                "(\"Kind\" = 'Inclusion') = (\"InclusionId\" IS NOT NULL)");
        });
    }
}

internal sealed class ClinicPriceListItemInclusionConfiguration : IEntityTypeConfiguration<ClinicPriceListItemInclusion>
{
    public void Configure(EntityTypeBuilder<ClinicPriceListItemInclusion> builder)
    {
        builder.HasOne<MedicalPackageInclusion>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.InclusionId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.ClientId, c.PriceListItemId, c.InclusionId }).IsUnique();
    }
}

/// <summary>Append-only snapshots: at most one current per request, and the rows always add up.</summary>
internal sealed class MedicalRequestCostEstimateConfiguration : IEntityTypeConfiguration<MedicalRequestCostEstimate>
{
    public void Configure(EntityTypeBuilder<MedicalRequestCostEstimate> builder)
    {
        builder.HasAlternateKey(e => new { e.ClientId, e.Id });
        builder.HasOne<MedicalRequest>().WithMany()
            .HasForeignKey(e => new { e.ClientId, e.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(e => new { e.ClientId, e.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalPackage>().WithMany()
            .HasForeignKey(e => new { e.ClientId, e.PackageId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CoveragePolicy>().WithMany()
            .HasForeignKey(e => new { e.ClientId, e.CoveragePolicyId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(e => e.Items).WithOne()
            .HasForeignKey(i => new { i.ClientId, i.EstimateId })
            .HasPrincipalKey(e => new { e.ClientId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.ClientId, e.MedicalRequestId, e.Sequence }).IsUnique();
        builder.HasIndex(e => new { e.ClientId, e.MedicalRequestId }).IsUnique()
            .HasFilter("\"IsCurrent\"")
            .HasDatabaseName("IX_MedicalRequestCostEstimates_Current");

        builder.Property(e => e.ClinicName).HasMaxLength(200);
        builder.Property(e => e.PolicyName).HasMaxLength(CoveragePolicy.NameMaxLength);
        builder.Property(e => e.LimitPerRequest).IsMoney();
        builder.Property(e => e.Total).IsMoney();
        builder.Property(e => e.CompanyTotal).IsMoney();
        builder.Property(e => e.CrewTotal).IsMoney();
        builder.Property(e => e.Currency).IsCurrency();
        builder.Ignore(e => e.Incomplete);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequestCostEstimates_Sequence", "\"Sequence\" >= 1");
            t.HasCheckConstraint(
                "CK_MedicalRequestCostEstimates_Totals",
                "\"CompanyTotal\" >= 0 AND \"CrewTotal\" >= 0 AND \"Total\" = \"CompanyTotal\" + \"CrewTotal\"");
            t.HasCheckConstraint("CK_MedicalRequestCostEstimates_Limit", "\"LimitPerRequest\" IS NULL OR \"LimitPerRequest\" >= 0");
            t.HasCheckConstraint("CK_MedicalRequestCostEstimates_Unpriced", "\"UnpricedCount\" >= 0");
            t.HasCheckConstraint("CK_MedicalRequestCostEstimates_Currency", Money.CurrencyCheck());
            t.HasCheckConstraint(
                "CK_MedicalRequestCostEstimates_CompanySharePercent",
                "(\"CoverageType\" IS NOT DISTINCT FROM 'PartiallyCovered') = (\"CompanySharePercent\" IS NOT NULL) "
                + "AND (\"CompanySharePercent\" IS NULL OR \"CompanySharePercent\" BETWEEN 1 AND 99)");
        });
    }
}

internal sealed class MedicalRequestCostEstimateItemConfiguration : IEntityTypeConfiguration<MedicalRequestCostEstimateItem>
{
    public void Configure(EntityTypeBuilder<MedicalRequestCostEstimateItem> builder)
    {
        builder.HasIndex(i => new { i.ClientId, i.EstimateId, i.Position }).IsUnique();

        builder.Property(i => i.ItemCode).HasMaxLength(ClinicPriceListItem.CodeMaxLength);
        builder.Property(i => i.ItemName).HasMaxLength(ClinicPriceListItem.NameMaxLength);
        builder.Property(i => i.Price).IsMoney();
        builder.Property(i => i.CompanyAmount).IsMoney();
        builder.Property(i => i.CrewAmount).IsMoney();

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequestCostEstimateItems_Position", "\"Position\" >= 1");
            t.HasCheckConstraint(
                "CK_MedicalRequestCostEstimateItems_Split",
                "\"CompanyAmount\" >= 0 AND \"CrewAmount\" >= 0 AND \"Price\" = \"CompanyAmount\" + \"CrewAmount\"");
        });
    }
}

/// <summary>One range per client and purpose.</summary>
internal sealed class ClientCostBenchmarkConfiguration : IEntityTypeConfiguration<ClientCostBenchmark>
{
    public void Configure(EntityTypeBuilder<ClientCostBenchmark> builder)
    {
        builder.HasOne<MedicalRequestPurpose>().WithMany()
            .HasForeignKey(b => new { b.ClientId, b.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => new { b.ClientId, b.PurposeId }).IsUnique();

        builder.Property(b => b.MinAmount).IsMoney();
        builder.Property(b => b.MaxAmount).IsMoney();
        builder.Property(b => b.Currency).IsCurrency();

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ClientCostBenchmarks_Range", "\"MinAmount\" >= 0 AND \"MaxAmount\" >= \"MinAmount\"");
            t.HasCheckConstraint("CK_ClientCostBenchmarks_Currency", Money.CurrencyCheck());
        });
    }
}
