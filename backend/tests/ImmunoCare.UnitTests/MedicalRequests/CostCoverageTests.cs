using System.Reflection;
using System.Text.Json;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The Cost &amp; Coverage tab's rules (medical-request-cost-tab.md, C1–C9; medical-request-detail.md, section 17).</summary>
public sealed class CostCoverageTests
{
    private const int Package = 7;
    private static readonly DateTimeOffset SubmittedAt = new(2026, 12, 7, 1, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ApprovedAt = SubmittedAt.AddHours(3);
    private static readonly DateOnly Day = new(2026, 12, 7);

    // ---- The split (C4) ----

    [Fact]
    public void CompanyCovered_PaysEverything()
    {
        var split = CostSplitCalculator.Split([5000m, 1200.50m], CoverageType.CompanyCovered, null, null);

        Assert.Equal((6200.50m, 6200.50m, 0m), (split.Total, split.CompanyTotal, split.CrewTotal));
        Assert.Equal(CoverageStatus.Covered, split.Status);
        Assert.Equal(("100.0", "0.0"), (split.CompanyPercent, split.CrewPercent));
        Assert.Null(split.RemainingLimit);
    }

    [Fact]
    public void PartiallyCovered_SplitsEachRow_AndTheTotalsAreTheRowSums()
    {
        var split = CostSplitCalculator.Split([1000m, 333.33m], CoverageType.PartiallyCovered, 70, null);

        Assert.Equal([new CostSplitRow(1000m, 700m, 300m), new CostSplitRow(333.33m, 233.33m, 100m)], split.Rows);
        Assert.Equal((1333.33m, 933.33m, 400m), (split.Total, split.CompanyTotal, split.CrewTotal));
        Assert.Equal(CoverageStatus.PartiallyCovered, split.Status);
        Assert.Equal(("70.0", "30.0"), (split.CompanyPercent, split.CrewPercent));
    }

    [Theory]
    [InlineData(CoverageType.SelfPay)]
    [InlineData(null)]
    public void SelfPay_OrNoCoverage_IsNotCovered(CoverageType? type)
    {
        var split = CostSplitCalculator.Split([800m], type, 50, 10000m);

        Assert.Equal((0m, 800m), (split.CompanyTotal, split.CrewTotal));
        Assert.Equal(CoverageStatus.NotCovered, split.Status);
        Assert.Equal(10000m, split.RemainingLimit);
    }

    [Fact]
    public void TheLimit_IsUsedUpInRowOrder_AndTheCrewPaysTheRest()
    {
        var split = CostSplitCalculator.Split([3000m, 2000m, 1000m], CoverageType.CompanyCovered, null, 4000m);

        Assert.Equal([1000m, 1000m], split.Rows.Skip(1).Select(r => r.Crew));
        Assert.Equal([3000m, 1000m, 0m], split.Rows.Select(r => r.Company));
        Assert.Equal((4000m, 2000m, 6000m), (split.CompanyTotal, split.CrewTotal, split.WantedCompanyTotal));
        Assert.Equal(CoverageStatus.ExceedsLimit, split.Status);
        Assert.Equal(0m, split.RemainingLimit);
    }

    [Fact]
    public void UnderTheLimit_TheRemainderIsShown()
    {
        var split = CostSplitCalculator.Split([3000m], CoverageType.PartiallyCovered, 50, 4000m);

        Assert.Equal(CoverageStatus.PartiallyCovered, split.Status);
        Assert.Equal(2500m, split.RemainingLimit);
    }

    [Fact]
    public void HalfACentavo_RoundsAwayFromZero()
    {
        // 0.01 × 50% = 0.005 → 0.01; the crew's part is what's left.
        var split = CostSplitCalculator.Split([0.01m, 100.01m], CoverageType.PartiallyCovered, 50, null);

        Assert.Equal([0.01m, 50.01m], split.Rows.Select(r => r.Company));
        Assert.Equal([0m, 50.00m], split.Rows.Select(r => r.Crew));
        Assert.Equal(0.01m, MoneyRules.ToCentavo(0.005m));
        Assert.Equal("0.01", MoneyRules.Text(0.005m));
        Assert.Equal("1234567.80", MoneyRules.Text(1234567.8m));
    }

    [Fact]
    public void ThePercentages_AlwaysAddUpTo100()
    {
        var split = CostSplitCalculator.Split([300m], CoverageType.PartiallyCovered, 33, null);

        Assert.Equal(("33.0", "67.0"), (split.CompanyPercent, split.CrewPercent));
        var nothing = CostSplitCalculator.Split([], CoverageType.CompanyCovered, null, null);
        Assert.Equal(("0.0", "0.0"), (nothing.CompanyPercent, nothing.CrewPercent));
    }

    [Fact]
    public void FractionsOfACentavo_OrNegativePrices_AreRefused()
    {
        Assert.Throws<ArgumentException>(() => CostSplitCalculator.Split([1.005m], CoverageType.CompanyCovered, null, null));
        Assert.Throws<ArgumentException>(() => CostSplitCalculator.Split([-1m], CoverageType.CompanyCovered, null, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => CostSplitCalculator.Split([1m], CoverageType.CompanyCovered, null, -1m));
    }

    // ---- The estimate's items (C1) ----

    private static readonly IReadOnlyList<CostInclusionFacts> Inclusions =
    [
        new(1, "Physical examination", false, 1),
        new(2, "Chest X-ray", false, 2),
        new(3, "Complete blood count", false, 3),
        new(4, "Drug test", true, 4),
    ];

    private static ClinicPriceListItem Item(int id, string code, decimal price, int? inclusion, DateOnly from, DateOnly? to = null, int version = 1, params int[] bundles) => new()
    {
        Id = id,
        ClinicId = 1,
        PackageId = Package,
        ItemCode = code,
        ItemName = code,
        Kind = bundles.Length > 0 ? PriceListItemKind.Bundle : PriceListItemKind.Inclusion,
        InclusionId = inclusion,
        Price = price,
        EffectiveFrom = from,
        EffectiveTo = to,
        Version = version,
        CoveredInclusions = [.. bundles.Select(b => new ClinicPriceListItemInclusion { InclusionId = b })],
    };

    [Fact]
    public void ThePriceEffectiveOnTheDay_IsUsed()
    {
        var items = new[]
        {
            Item(1, "PE", 500m, 1, new(2026, 1, 1), to: Day, version: 1),
            Item(2, "PE", 650m, 1, Day, version: 2),
        };

        Assert.Equal(500m, Assert.Single(CostEstimateBuilder.Lines(Package, Inclusions, items, Day.AddDays(-1)).Lines).Price);
        var line = Assert.Single(CostEstimateBuilder.Lines(Package, Inclusions, items, Day).Lines);
        Assert.Equal((650m, 2, 2), (line.Price, line.PriceListItemId, line.PriceListVersion));
        Assert.Empty(CostEstimateBuilder.Lines(Package, Inclusions, items, new(2025, 12, 31)).Lines);
    }

    [Fact]
    public void ABundle_CoversItsInclusions_TheRestArePricedAlone_AndTheUnpricedAreCounted()
    {
        var items = new[]
        {
            Item(1, "PE", 500m, 1, Day),
            Item(2, "XRAY", 400m, 2, Day),
            Item(3, "BASIC", 800m, null, Day, bundles: [1, 2]),
            Item(4, "DRUG", 300m, 4, Day),
            Item(5, "OTHER-PACKAGE", 99m, 3, Day),
        };
        items[4].PackageId = Package + 1;

        var result = CostEstimateBuilder.Lines(Package, Inclusions, items, Day);

        Assert.Equal(["BASIC", "DRUG"], result.Lines.Select(l => l.ItemCode));
        Assert.Equal([false, true], result.Lines.Select(l => l.IsConditional));
        Assert.Equal(1, result.UnpricedCount);
    }

    [Fact]
    public void ABundleWithAnInclusionNotInThePackage_IsNotUsed()
    {
        var items = new[] { Item(1, "BIG", 800m, null, Day, bundles: [1, 99]), Item(2, "PE", 500m, 1, Day) };

        Assert.Equal(["PE"], CostEstimateBuilder.Lines(Package, Inclusions, items, Day).Lines.Select(l => l.ItemCode));
    }

    [Fact]
    public void MoreThanOneCurrency_IsRefused()
    {
        var items = new[] { Item(1, "PE", 500m, 1, Day), Item(2, "XRAY", 400m, 2, Day) };
        items[1].Currency = "USD";

        Assert.Throws<InvalidOperationException>(() => CostEstimateBuilder.Lines(Package, Inclusions, items, Day));
    }

    // ---- Snapshots (C2) ----

    private static CostEstimateInput Input(int? clinic = 1, CoverageType? type = CoverageType.CompanyCovered, decimal? limit = null, params decimal[] prices) => new(
        ClientId: 1,
        MedicalRequestId: 10,
        ClinicId: clinic,
        ClinicName: clinic is null ? null : $"Clinic {clinic}",
        PackageId: Package,
        CoverageType: type,
        CompanySharePercent: null,
        CoverageOverriddenFromPolicy: false,
        Policy: new CostPolicyTerms(3, "Crew medical", 2, limit),
        Lines: new([.. prices.Select((p, i) => new CostEstimateLine($"I{i}", $"Item {i}", PriceListItemKind.Inclusion, false, p, i + 1, 1))], 0),
        PricedOn: Day,
        At: SubmittedAt,
        By: 5);

    [Fact]
    public void Submit_TakesTheFirstSnapshot_NotFrozen()
    {
        var estimate = CostEstimateSnapshots.OnSubmit(Input(prices: [500m, 400m]), null);

        Assert.Equal((1, CostEstimateReason.Submitted, true, (DateTimeOffset?)null), (estimate.Sequence, estimate.Reason, estimate.IsCurrent, estimate.FrozenAt));
        Assert.Equal((900m, 900m, 0m), (estimate.Total, estimate.CompanyTotal, estimate.CrewTotal));
        Assert.Equal([1, 2], estimate.Items.Select(i => i.Position));
        Assert.Equal(("Crew medical", 2), (estimate.PolicyName, estimate.PolicyVersion));
    }

    [Fact]
    public void Approve_RePrices_AndFreezes()
    {
        var submitted = CostEstimateSnapshots.OnSubmit(Input(prices: [500m]), null);

        var approved = CostEstimateSnapshots.OnApprove(Input(prices: [650m]) with { At = ApprovedAt }, submitted);

        Assert.False(submitted.IsCurrent);
        Assert.Equal((2, CostEstimateReason.Approved, ApprovedAt, 650m), (approved.Sequence, approved.Reason, approved.FrozenAt, approved.Total));
        Assert.Throws<InvalidOperationException>(() => CostEstimateSnapshots.OnApprove(Input(prices: [1m]), approved));
        Assert.Throws<InvalidOperationException>(() => CostEstimateSnapshots.OnSubmit(Input(prices: [1m]), approved));
    }

    [Fact]
    public void AClinicChange_RePricesAtTheNewClinic_WithTheApprovedCoverage()
    {
        var approved = CostEstimateSnapshots.OnApprove(Input(limit: 1000m, prices: [800m]) with { At = ApprovedAt }, null);
        var moved = Input(clinic: 2, type: CoverageType.SelfPay, limit: 99999m, prices: [900m, 300m]) with { Policy = new CostPolicyTerms(4, "Newer", 3, 99999m) };

        var changed = CostEstimateSnapshots.OnClinicChanged(moved, approved)!;

        Assert.False(approved.IsCurrent);
        Assert.Equal((CostEstimateReason.ClinicChanged, 2, 2), (changed.Reason, changed.Sequence, changed.ClinicId));
        Assert.Equal((CoverageType.CompanyCovered, 3, "Crew medical", 1000m), (changed.CoverageType!.Value, changed.CoveragePolicyId!.Value, changed.PolicyName, changed.LimitPerRequest!.Value));
        Assert.Equal((1200m, 1000m, 200m), (changed.Total, changed.CompanyTotal, changed.CrewTotal));
        Assert.NotNull(changed.FrozenAt);
    }

    [Fact]
    public void TheSameClinic_OrNoEstimate_TakesNoSnapshot()
    {
        var approved = CostEstimateSnapshots.OnApprove(Input(prices: [800m]), null);

        Assert.Null(CostEstimateSnapshots.OnClinicChanged(Input(prices: [900m]), approved));
        Assert.Null(CostEstimateSnapshots.OnClinicChanged(Input(clinic: 2, prices: [900m]), null));
        Assert.True(approved.IsCurrent);
    }

    [Fact]
    public void ACrewShare_IsKeptOnlyForPartialCoverage()
    {
        var estimate = CostEstimateSnapshots.OnSubmit(Input(prices: [100m]) with { CompanySharePercent = 60 }, null);

        Assert.Null(estimate.CompanySharePercent);
    }

    [Fact]
    public void ABackfill_IsFrozenAtTheApproval_NotWhenItRuns()
    {
        var approved = CostEstimateSnapshots.Backfilled(Input(prices: [800m]), ApprovedAt);
        var pending = CostEstimateSnapshots.Backfilled(Input(prices: [800m]), null);

        Assert.Equal((CostEstimateReason.Backfilled, 1, ApprovedAt), (approved.Reason, approved.Sequence, approved.FrozenAt!.Value));
        Assert.Null(pending.FrozenAt);
        Assert.Throws<InvalidOperationException>(() => CostEstimateSnapshots.OnApprove(Input(prices: [1m]), approved));
        Assert.Equal(CostEstimateReason.Approved, CostEstimateSnapshots.OnApprove(Input(prices: [1m]), pending).Reason);
    }

    [Fact]
    public void APriceListsVersions_MayNotOverlap_OrRepeatANumber()
    {
        Assert.Empty(ClinicPriceLists.Conflicts([Item(1, "PE", 500m, 1, new(2026, 1, 1), to: Day, version: 1), Item(2, "PE", 650m, 1, Day, version: 2)]));
        Assert.Equal(["PE"], ClinicPriceLists.Conflicts([Item(1, "PE", 500m, 1, new(2026, 1, 1), to: Day.AddDays(1)), Item(2, "PE", 650m, 1, Day, version: 2)]));
        Assert.Equal(["PE"], ClinicPriceLists.Conflicts([Item(1, "PE", 500m, 1, new(2026, 1, 1)), Item(2, "PE", 650m, 1, Day, version: 2)]));
        Assert.Equal(["PE"], ClinicPriceLists.Conflicts([Item(1, "PE", 500m, 1, new(2026, 1, 1), to: Day), Item(2, "PE", 650m, 1, Day)]));
        Assert.Empty(ClinicPriceLists.Conflicts([Item(1, "PE", 500m, 1, Day), Item(2, "XRAY", 650m, 2, Day)]));
    }

    [Fact]
    public void NoClinic_IsIncomplete()
    {
        var estimate = CostEstimateSnapshots.OnSubmit(Input(clinic: null) with { Lines = CostEstimateLines.Empty }, null);

        Assert.True(estimate.Incomplete);
        Assert.Equal(0m, estimate.Total);
    }

    // ---- Insights (C9) ----

    private static IReadOnlyList<CostInsightView> Insights(MedicalRequestCostEstimate estimate, CostBenchmarkRange? benchmark = null, MedicalRequestCostEstimate? before = null) =>
        CostInsightRules.Evaluate(estimate, CostTabBuilder.SplitOf(estimate), benchmark, before);

    private static IReadOnlyList<string> Keys(IEnumerable<CostInsightView> insights) => [.. insights.Select(i => i.Key)];

    [Fact]
    public void FullCoverage_SaysSo_AndThatTheCrewPaysNothing()
    {
        var insights = Insights(CostEstimateSnapshots.OnSubmit(Input(prices: [800m]), null));

        Assert.Equal(["covered-full", "no-crew-share"], Keys(insights));
        Assert.Equal("100.0", insights[0].Params["percent"]);
    }

    [Fact]
    public void PartialCoverage_GivesTheCrewsAmount()
    {
        var estimate = CostEstimateSnapshots.OnSubmit(Input(type: CoverageType.PartiallyCovered, prices: [800m]) with { CompanySharePercent = 75 }, null);

        var insight = Assert.Single(Insights(estimate));

        Assert.Equal(("covered-partial", "75.0", "200.00"), (insight.Key, insight.Params["percent"], insight.Params["amount"]));
    }

    [Fact]
    public void SelfPay_IsAWarning()
    {
        var insight = Assert.Single(Insights(CostEstimateSnapshots.OnSubmit(Input(type: CoverageType.SelfPay, prices: [800m]), null)));

        Assert.Equal(("self-pay", "warning"), (insight.Key, insight.Tone));
    }

    [Fact]
    public void OverTheLimit_GivesTheLimitAndTheAmountOver()
    {
        var insight = Insights(CostEstimateSnapshots.OnSubmit(Input(limit: 500m, prices: [800m]), null))[0];

        Assert.Equal(("exceeds-limit", "danger", "500.00", "300.00"), (insight.Key, insight.Tone, insight.Params["limit"], insight.Params["amount"]));
    }

    [Theory]
    [InlineData(800, "within-benchmark")]
    [InlineData(1500, "above-benchmark")]
    [InlineData(300, "below-benchmark")]
    public void TheTotal_IsComparedWithTheBenchmark(int total, string key)
    {
        var insights = Insights(CostEstimateSnapshots.OnSubmit(Input(type: CoverageType.SelfPay, prices: [total]), null), new CostBenchmarkRange(500m, 1000m));

        var insight = insights.Single(i => i.Key.EndsWith("-benchmark", StringComparison.Ordinal));
        Assert.Equal((key, "500.00", "1000.00"), (insight.Key, insight.Params["min"], insight.Params["max"]));
    }

    [Fact]
    public void AnIncompleteEstimate_IsNotCompared_AndNamesTheUnpriced()
    {
        var estimate = CostEstimateSnapshots.OnSubmit(Input(type: CoverageType.SelfPay, prices: [300m]) with { Lines = new([], 2) }, null);

        var insights = Insights(estimate, new CostBenchmarkRange(500m, 1000m));

        Assert.Equal(["self-pay", "components-unpriced"], Keys(insights));
        Assert.Equal(("2", "Clinic 1"), (insights[1].Params["count"], insights[1].Params["clinic"]));
    }

    [Fact]
    public void AClinicChange_SaysHowTheEstimateChanged()
    {
        var approved = CostEstimateSnapshots.OnApprove(Input(type: CoverageType.SelfPay, prices: [800m]), null);
        var changed = CostEstimateSnapshots.OnClinicChanged(Input(clinic: 2, prices: [950m]), approved)!;

        var insight = Insights(changed, before: approved).Single(i => i.Key == "estimate-changed");

        Assert.Equal(("800.00", "950.00", "2026-12-07"), (insight.Params["from"], insight.Params["to"], insight.Params["date"]));
    }

    // ---- The tab (C8) ----

    [Fact]
    public void WithoutAnEstimate_EverySectionIsSentWithoutData()
    {
        var tab = CostTabBuilder.Build(new CostTabFacts(MedicalRequestStage.Draft, [], null, 1));

        Assert.Equal(CostTabSectionTypes.Default, tab.Sections.Select(s => s.Type));
        Assert.All(tab.Sections, s => Assert.Null(s.Data));
        Assert.Equal(("estimated", "PHP"), (tab.Basis, tab.Currency));
    }

    [Fact]
    public void TheTab_ShowsTheCurrentEstimate_WithAmountsAsText()
    {
        var submitted = CostEstimateSnapshots.OnSubmit(Input(limit: 5000m, prices: [500m, 400m]), null);
        var approved = CostEstimateSnapshots.OnApprove(Input(limit: 5000m, prices: [650m, 400m]) with { At = ApprovedAt }, submitted);

        var tab = CostTabBuilder.Build(new CostTabFacts(MedicalRequestStage.Approved, [approved, submitted], null, 1));

        var overview = (CostOverviewSection)tab.Sections[0].Data!;
        Assert.Equal((new MoneyView("1050.00", "PHP"), (MoneyView?)null), (overview.Estimated, overview.Actual));
        var coverage = (CoverageDetailsSection)tab.Sections[1].Data!;
        Assert.Equal((CoverageStatus.Covered, "3950.00", "Crew medical"), (coverage.Status, coverage.RemainingLimit!.Amount, coverage.Policy!.Name));
        var breakdown = (CostBreakdownSection)tab.Sections[2].Data!;
        Assert.Equal(["650.00", "400.00"], breakdown.Rows.Select(r => r.Estimated.Amount));
        Assert.Equal("Clinic 1", breakdown.Rows[0].Provider);
        var distribution = (CostDistributionSection)tab.Sections[3].Data!;
        Assert.Equal(["61.9", "38.1"], distribution.Slices.Select(s => s.Percent));
        var tracker = (CostSettlementTrackerSection)tab.Sections[4].Data!;
        Assert.Equal(["completed", "completed", "upcoming", "upcoming"], tracker.Steps.Select(s => s.State));
        Assert.Equal((SubmittedAt, ApprovedAt), (tracker.Steps[0].At!.Value, tracker.Steps[1].At!.Value));
    }

    [Fact]
    public void TheDistribution_FoldsTheRowsAfterTheThird_IntoOther_WhenThereAreMoreThanFour()
    {
        var five = CostEstimateSnapshots.OnSubmit(Input(prices: [500m, 300m, 0m, 100m, 60m, 40m]), null);
        var four = CostEstimateSnapshots.OnSubmit(Input(prices: [500m, 300m, 0m, 100m, 100m]), null);

        var folded = (CostDistributionSection)CostTabBuilder.Build(new CostTabFacts(MedicalRequestStage.PendingApproval, [five], null, 1)).Sections[3].Data!;
        var kept = (CostDistributionSection)CostTabBuilder.Build(new CostTabFacts(MedicalRequestStage.PendingApproval, [four], null, 1)).Sections[3].Data!;

        // Five priced rows (the 0 is left out): the first three, then 60 + 40 as "Other".
        Assert.Equal(
            [("Item 0", "500.00", "50.0", false), ("Item 1", "300.00", "30.0", false), ("Item 3", "100.00", "10.0", false), ("", "100.00", "10.0", true)],
            folded.Slices.Select(s => (s.Item, s.Amount.Amount, s.Percent, s.Other)));
        Assert.Equal(CostTabBuilder.MaxSlices, kept.Slices.Count);
        Assert.DoesNotContain(kept.Slices, s => s.Other);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, "current", "upcoming")]
    [InlineData(MedicalRequestStage.Rejected, "stopped", "stopped")]
    [InlineData(MedicalRequestStage.Cancelled, "stopped", "stopped")]
    public void BeforeApproval_CoverageIsNotConfirmed(MedicalRequestStage stage, string coverage, string later)
    {
        var submitted = CostEstimateSnapshots.OnSubmit(Input(prices: [500m]), null);

        var tracker = (CostSettlementTrackerSection)CostTabBuilder.Build(new CostTabFacts(stage, [submitted], null, 1)).Sections[4].Data!;

        Assert.Equal(["completed", coverage, later, later], tracker.Steps.Select(s => s.State));
    }

    [Fact]
    public void ASectionThatFails_IsSentAsAnError_AndTheOthersAreUnaffected()
    {
        var broken = CostEstimateSnapshots.OnSubmit(Input(prices: [500m]), null);
        broken.Items[0].Price = 0.001m; // Not whole centavos: the split refuses it.

        var tab = CostTabBuilder.Build(new CostTabFacts(MedicalRequestStage.PendingApproval, [broken], null, 1));

        Assert.All(tab.Sections, s => Assert.True(s.Error ? s.Data is null : s.Data is not null));
        Assert.Contains(tab.Sections, s => s.Type == CostTabSectionTypes.CostDistribution && !s.Error);
        Assert.Contains(tab.Sections, s => s.Type == CostTabSectionTypes.CostOverview && s.Error);
    }

    [Fact]
    public void TheTab_SerializesAmountsAsStrings_AndNeverTheCrewMember()
    {
        var estimate = CostEstimateSnapshots.OnSubmit(Input(type: CoverageType.PartiallyCovered, prices: [800m]) with { CompanySharePercent = 75 }, null);

        var json = JsonSerializer.Serialize(CostTabBuilder.Build(new CostTabFacts(MedicalRequestStage.PendingApproval, [estimate], null, 42)), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"estimated\":{\"amount\":\"800.00\",\"currency\":\"PHP\"}", json, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"PartiallyCovered\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("crewMemberId", json, StringComparison.Ordinal);
        Assert.DoesNotContain("42", json, StringComparison.Ordinal);
    }

    // ---- Money is never floating point (section 17.1) ----

    [Fact]
    public void NoCostType_HasAFloatingPointMember()
    {
        var types = new[] { typeof(ClinicPriceListItem), typeof(MedicalRequestCostEstimate) }.Select(t => t.Assembly)
            .Concat([typeof(CostTabBuilder).Assembly])
            .Distinct()
            .SelectMany(a => a.GetTypes())
            .Where(t => t.Namespace is "ImmunoCare.Domain.Medical" or "ImmunoCare.Application.MedicalRequests")
            .Where(t => t.Name.Contains("Cost", StringComparison.Ordinal) || t.Name.Contains("PriceList", StringComparison.Ordinal) || t.Name.Contains("Money", StringComparison.Ordinal)
                || t.Name.Contains("Coverage", StringComparison.Ordinal))
            .ToList();

        Assert.True(types.Count >= 20, $"Only {types.Count} cost types found.");
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in types)
        {
            var members = type.GetProperties(all).Select(p => (p.Name, Type: p.PropertyType))
                .Concat(type.GetFields(all).Select(f => (f.Name, Type: f.FieldType)))
                .Concat(type.GetMethods(all).SelectMany(m => m.GetParameters().Select(p => (Name: $"{m.Name}({p.Name})", Type: p.ParameterType)).Append((m.Name, m.ReturnType))));
            foreach (var (name, memberType) in members)
            {
                var underlying = Nullable.GetUnderlyingType(memberType) ?? memberType;
                Assert.False(underlying == typeof(double) || underlying == typeof(float) || underlying == typeof(Half), $"{type.Name}.{name} is floating point.");
            }
        }
    }
}
