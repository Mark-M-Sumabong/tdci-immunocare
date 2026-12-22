using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence.Seeding;

/// <summary>
/// DEVELOPMENT SEED DATA ONLY, FOR BUSINESS REVIEW (medical-request-cost-tab.md, C3.1, C5). The prices, the limit and
/// the benchmark are made up to show the Cost &amp; Coverage tab; they are not real clinic rates. WellCare gets no
/// prices: it doesn't offer PEME in the seed (Q7).
/// </summary>
internal sealed class DemoCostSeeder(ImmunoCareDbContext db, ChangeHistoryScope changeHistory) : IDemoCostSeeder
{
    public const string PemePolicyName = "Company Medical (PEME)";
    public const decimal PemeLimitPerRequest = 10_000.00m;
    public static readonly DateOnly PricesFrom = new(2026, 1, 1);
    public static readonly (decimal Min, decimal Max) PemeBenchmark = (7_500.00m, 9_000.00m);

    /// <summary>
    /// The PEME cost items (C1): one bundle and three single inclusions. Inclusions have no code, so they are found by
    /// the start of their name in the standard PEME package.
    /// </summary>
    internal static readonly IReadOnlyList<DemoCostItem> PemeItems =
    [
        new("PEME-BASIC", "PEME Examination (Basic)", PriceListItemKind.Bundle,
        [
            "Medical History & Physical Exam", "Laboratory Tests", "Chest X-ray", "ECG", "Vision & Hearing Test", "Fit-to-Work Evaluation",
        ]),
        new("DRUG-ALCOHOL", "Drug & Alcohol Test", PriceListItemKind.Inclusion, ["Drug & Alcohol Test"]),
        new("SEAFARER-CERT", "Seafarer Medical Certificate", PriceListItemKind.Inclusion, ["Seafarer Medical Certificate"]),
        new("DIGITAL-RESULTS", "Digital Results to ImmunoCare", PriceListItemKind.Inclusion, ["Digital Results to ImmunoCare"]),
    ];

    /// <summary>Each clinic's prices, in the order of <see cref="PemeItems"/>.</summary>
    internal static readonly IReadOnlyList<(string Clinic, decimal[] Prices)> PemePrices =
    [
        ("HealthFirst Medical Center", [6_500.00m, 800.00m, 500.00m, 0.00m]),
        ("MetroHealth Diagnostic Center", [7_200.00m, 900.00m, 500.00m, 0.00m]),
    ];

    public async Task<DemoCostSeedResult> SeedAsync(CancellationToken cancellationToken)
    {
        // Fictional development data: no change history entries for it, as with the rest of the demo data.
        changeHistory.Suppressed = true;

        var clientId = await db.Clients.AsNoTracking()
            .Where(c => c.Code == DemoDataSeeder.DemoClientCode)
            .Select(c => (int?)c.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (clientId is not { } demo)
        {
            return new DemoCostSeedResult(false, 0, 0, 0, []);
        }

        var purposeId = await db.MedicalRequestPurposes.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.ClientId == demo && p.Code == StandardLookups.PemeCode)
            .Select(p => p.Id)
            .SingleAsync(cancellationToken);

        var policiesAdded = 0;
        if (!await db.CoveragePolicies.IgnoreQueryFilters().AnyAsync(p => p.ClientId == demo && p.PurposeId == purposeId && p.IsActive, cancellationToken))
        {
            db.CoveragePolicies.Add(new CoveragePolicy
            {
                ClientId = demo,
                PurposeId = purposeId,
                Name = PemePolicyName,
                Version = 1,
                CoverageType = CoverageType.CompanyCovered,
                LimitPerRequest = PemeLimitPerRequest,
            });
            policiesAdded++;
        }

        var benchmarksAdded = 0;
        if (!await db.ClientCostBenchmarks.IgnoreQueryFilters().AnyAsync(b => b.ClientId == demo && b.PurposeId == purposeId, cancellationToken))
        {
            db.ClientCostBenchmarks.Add(new ClientCostBenchmark
            {
                ClientId = demo,
                PurposeId = purposeId,
                MinAmount = PemeBenchmark.Min,
                MaxAmount = PemeBenchmark.Max,
            });
            benchmarksAdded++;
        }

        var (itemsAdded, missing) = await AddPricesAsync(demo, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return new DemoCostSeedResult(true, policiesAdded, itemsAdded, benchmarksAdded, missing);
    }

    private async Task<(int Added, IReadOnlyList<string> Missing)> AddPricesAsync(int demo, CancellationToken cancellationToken)
    {
        var package = await db.MedicalPackages.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.ClientId == demo && p.Code == StandardServiceCoverage.SeafarerPemePackageCode)
            .Select(p => (int?)p.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (package is not { } packageId)
        {
            return (0, [.. PemeItems.Select(i => i.Code)]);
        }

        var inclusions = await db.MedicalPackageInclusions.IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.ClientId == demo && i.PackageId == packageId)
            .Select(i => new { i.Id, i.Name })
            .ToListAsync(cancellationToken);
        int? Find(string prefix) => inclusions.SingleOrDefault(i => i.Name.StartsWith(prefix, StringComparison.Ordinal))?.Id;

        var clinicNames = PemePrices.Select(p => p.Clinic).ToList();
        var clinics = await db.Clinics.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.ClientId == demo && clinicNames.Contains(c.Name))
            .ToDictionaryAsync(c => c.Name, c => c.Id, cancellationToken);
        var clinicIds = clinics.Values.ToList();
        var existing = await db.ClinicPriceListItems.IgnoreQueryFilters()
            .Where(i => i.ClientId == demo && clinicIds.Contains(i.ClinicId))
            .ToListAsync(cancellationToken);

        var added = new List<ClinicPriceListItem>();
        var missing = new List<string>();
        foreach (var (clinicName, prices) in PemePrices)
        {
            if (!clinics.TryGetValue(clinicName, out var clinicId))
            {
                continue;
            }

            foreach (var (item, price) in PemeItems.Zip(prices))
            {
                if (existing.Any(i => i.ClinicId == clinicId && i.ItemCode == item.Code))
                {
                    continue;
                }

                var ids = item.Inclusions.Select(Find).ToList();
                if (ids.Any(id => id is null))
                {
                    missing.Add(item.Code);
                    continue;
                }

                added.Add(new ClinicPriceListItem
                {
                    ClientId = demo,
                    ClinicId = clinicId,
                    ItemCode = item.Code,
                    ItemName = item.Name,
                    Kind = item.Kind,
                    PackageId = packageId,
                    InclusionId = item.Kind == PriceListItemKind.Inclusion ? ids[0] : null,
                    Price = price,
                    EffectiveFrom = PricesFrom,
                    Version = 1,
                    SortOrder = PemeItems.ToList().IndexOf(item) + 1,
                    CoveredInclusions = item.Kind == PriceListItemKind.Bundle
                        ? [.. ids.Select(id => new ClinicPriceListItemInclusion { ClientId = demo, InclusionId = id!.Value })]
                        : [],
                });
            }
        }

        if (ClinicPriceLists.Conflicts([.. existing, .. added]) is { Count: > 0 } conflicts)
        {
            throw new InvalidOperationException($"The demo price lists would overlap: {string.Join(", ", conflicts)}.");
        }

        db.ClinicPriceListItems.AddRange(added);
        return (added.Count, missing.Distinct().ToList());
    }

    public async Task<int> RemoveEmptyBackfillsAsync(CancellationToken cancellationToken)
    {
        changeHistory.Suppressed = true;
        var demo = await db.Clients.AsNoTracking().Where(c => c.Code == DemoDataSeeder.DemoClientCode).Select(c => (int?)c.Id).SingleOrDefaultAsync(cancellationToken);
        if (demo is null)
        {
            return 0;
        }

        var empty = await db.MedicalRequestCostEstimates.IgnoreQueryFilters()
            .Where(e => e.ClientId == demo && e.Reason == CostEstimateReason.Backfilled && e.Sequence == 1 && e.IsCurrent && !e.Items.Any())
            .ToListAsync(cancellationToken);
        db.MedicalRequestCostEstimates.RemoveRange(empty);
        await db.SaveChangesAsync(cancellationToken);
        return empty.Count;
    }
}

/// <param name="Inclusions">The start of the name of each inclusion the item prices.</param>
internal sealed record DemoCostItem(string Code, string Name, PriceListItemKind Kind, IReadOnlyList<string> Inclusions);
