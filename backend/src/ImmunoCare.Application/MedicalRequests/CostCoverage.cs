using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Cost & Coverage tab (medical-request-cost-tab.md; contract in medical-request-detail.md, section 17). All money is
// decimal, rounded only where C4 says, and sent as strings with two decimals (C7). Nothing here uses double or float.

/// <summary>The money rules of section 17.1: rounding to the centavo and the API's text forms.</summary>
public static class MoneyRules
{
    /// <summary>To the centavo, half away from zero (C4, Q4): ₱0.005 → ₱0.01.</summary>
    public static decimal ToCentavo(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>An amount as the API sends it: "8200.00".</summary>
    public static string Text(decimal amount) => ToCentavo(amount).ToString("F2", CultureInfo.InvariantCulture);

    /// <summary>A percentage as the API sends it, one decimal: "87.5".</summary>
    public static string PercentText(decimal percent) =>
        Math.Round(percent, 1, MidpointRounding.AwayFromZero).ToString("F1", CultureInfo.InvariantCulture);

    /// <summary>True when the amount is whole centavos, as <c>numeric(18,2)</c> stores it.</summary>
    public static bool IsCentavos(decimal amount) => amount == decimal.Round(amount, 2);
}

/// <summary>How far the company covers a request (C4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CoverageStatus>))]
public enum CoverageStatus
{
    Covered,
    PartiallyCovered,
    ExceedsLimit,
    NotCovered,
}

/// <summary>The coverage policy's terms an estimate uses (C3): the request's own type and share come from Step 2.</summary>
/// <param name="LimitPerRequest">Null for no limit.</param>
public sealed record CostPolicyTerms(int? PolicyId, string? Name, int? Version, decimal? LimitPerRequest)
{
    public static readonly CostPolicyTerms None = new(null, null, null, null);
}

public sealed record CostSplitRow(decimal Price, decimal Company, decimal Crew);

/// <param name="WantedCompanyTotal">What the share alone would cover, before the limit.</param>
/// <param name="RemainingLimit">The limit minus the company total, never below 0; null without a limit.</param>
public sealed record CostSplit(
    IReadOnlyList<CostSplitRow> Rows,
    decimal Total,
    decimal CompanyTotal,
    decimal CrewTotal,
    decimal WantedCompanyTotal,
    CoverageStatus Status,
    decimal? RemainingLimit)
{
    /// <summary>The company total as a percentage of the cost, one decimal; "0.0" for a cost of 0.</summary>
    public string CompanyPercent => Total == 0 ? MoneyRules.PercentText(0) : MoneyRules.PercentText(100m * CompanyTotal / Total);

    /// <summary>100 minus <see cref="CompanyPercent"/>, so the two always add up to 100.0.</summary>
    public string CrewPercent =>
        Total == 0 ? MoneyRules.PercentText(0) : MoneyRules.PercentText(100m - decimal.Parse(CompanyPercent, CultureInfo.InvariantCulture));
}

/// <summary>
/// The one cost split (C4), a pure function. Per row, in table order: the company's wanted part is the price times
/// the share, rounded to the centavo; the limit is used up row by row; the crew pays the rest. Totals are the sums.
/// </summary>
public static class CostSplitCalculator
{
    public static CostSplit Split(IReadOnlyList<decimal> prices, CoverageType? coverageType, int? companySharePercent, decimal? limitPerRequest)
    {
        if (prices.Any(price => price < 0 || !MoneyRules.IsCentavos(price)))
        {
            throw new ArgumentException("Prices are whole centavos and never negative.", nameof(prices));
        }

        if (limitPerRequest is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limitPerRequest), "A limit is never negative.");
        }

        var share = coverageType switch
        {
            CoverageType.CompanyCovered => 100,
            CoverageType.PartiallyCovered => companySharePercent ?? 0,
            _ => 0,
        };

        var limitLeft = limitPerRequest;
        var rows = new List<CostSplitRow>(prices.Count);
        var wantedTotal = 0m;
        foreach (var price in prices)
        {
            var wanted = MoneyRules.ToCentavo(price * share / 100m);
            wantedTotal += wanted;
            var company = limitLeft is { } left ? Math.Min(wanted, left) : wanted;
            limitLeft -= company;
            rows.Add(new CostSplitRow(price, company, price - company));
        }

        var total = rows.Sum(r => r.Price);
        var companyTotal = rows.Sum(r => r.Company);
        var status = coverageType switch
        {
            null or CoverageType.SelfPay => CoverageStatus.NotCovered,
            _ when companyTotal < wantedTotal => CoverageStatus.ExceedsLimit,
            CoverageType.CompanyCovered => CoverageStatus.Covered,
            _ => CoverageStatus.PartiallyCovered,
        };
        decimal? remaining = limitPerRequest is { } limit ? Math.Max(0, limit - companyTotal) : null;
        return new CostSplit(rows, total, companyTotal, total - companyTotal, wantedTotal, status, remaining);
    }
}

/// <summary>A package inclusion, as pricing needs it.</summary>
public sealed record CostInclusionFacts(int Id, string Name, bool IsConditional, int SortOrder);

public sealed record CostEstimateLine(
    string ItemCode,
    string ItemName,
    PriceListItemKind Kind,
    bool IsConditional,
    decimal Price,
    int? PriceListItemId,
    int? PriceListVersion);

/// <param name="UnpricedCount">Inclusions with no price at the clinic: the estimate is incomplete.</param>
public sealed record CostEstimateLines(IReadOnlyList<CostEstimateLine> Lines, int UnpricedCount)
{
    public static readonly CostEstimateLines Empty = new([], 0);
}

/// <summary>
/// Which priced items make up a request's estimate (C1): the versions effective on the date; bundles first, when every
/// inclusion they cover is in the package and not already covered; then each remaining inclusion with its own price.
/// An inclusion with no price is not a row but counts as unpriced.
/// </summary>
public static class CostEstimateBuilder
{
    public static CostEstimateLines Lines(int packageId, IReadOnlyList<CostInclusionFacts> inclusions, IEnumerable<ClinicPriceListItem> clinicItems, DateOnly on)
    {
        var effective = clinicItems
            .Where(item => item.PackageId == packageId && item.IsEffectiveOn(on))
            .GroupBy(item => item.ItemCode)
            .Select(versions => versions.MaxBy(item => item.Version)!)
            .ToList();
        if (effective.Select(item => item.Currency).Distinct().Count() > 1)
        {
            throw new InvalidOperationException("A clinic's price list has more than one currency; conversion is out of scope.");
        }

        var packageInclusions = inclusions.Select(i => i.Id).ToHashSet();
        var covered = new HashSet<int>();
        var lines = new List<CostEstimateLine>();
        foreach (var bundle in effective.Where(i => i.Kind == PriceListItemKind.Bundle).OrderBy(i => i.SortOrder).ThenBy(i => i.ItemCode, StringComparer.Ordinal))
        {
            var ids = bundle.CoveredInclusions.Select(c => c.InclusionId).ToList();
            if (ids.Count > 0 && ids.All(packageInclusions.Contains) && !ids.Any(covered.Contains))
            {
                covered.UnionWith(ids);
                lines.Add(new CostEstimateLine(bundle.ItemCode, bundle.ItemName, bundle.Kind, false, bundle.Price, bundle.Id, bundle.Version));
            }
        }

        var single = effective
            .Where(i => i.Kind == PriceListItemKind.Inclusion && i.InclusionId is not null)
            .GroupBy(i => i.InclusionId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(i => i.SortOrder).First());
        var unpriced = 0;
        foreach (var inclusion in inclusions.OrderBy(i => i.SortOrder))
        {
            if (covered.Contains(inclusion.Id))
            {
                continue;
            }

            if (single.TryGetValue(inclusion.Id, out var item))
            {
                lines.Add(new CostEstimateLine(item.ItemCode, item.ItemName, item.Kind, inclusion.IsConditional, item.Price, item.Id, item.Version));
            }
            else
            {
                unpriced++;
            }
        }

        return new CostEstimateLines(lines, unpriced);
    }
}

/// <summary>Checks on a clinic's price list (C1), made wherever prices are written.</summary>
public static class ClinicPriceLists
{
    /// <summary>
    /// The item codes of a clinic whose versions overlap in time or repeat a version number. The database has no
    /// exclusion constraint for this (it would need the btree_gist extension, as for clinic slots), so writers check.
    /// </summary>
    public static IReadOnlyList<string> Conflicts(IEnumerable<ClinicPriceListItem> items) =>
    [
        .. items.GroupBy(i => (i.ClinicId, i.ItemCode))
            .Where(g =>
            {
                var versions = g.OrderBy(i => i.EffectiveFrom).ToList();
                return versions.Select(i => i.Version).Distinct().Count() != versions.Count
                    || versions.Zip(versions.Skip(1)).Any(pair => pair.First.EffectiveTo is not { } end || end > pair.Second.EffectiveFrom);
            })
            .Select(g => g.Key.ItemCode)
            .Order(StringComparer.Ordinal),
    ];
}

/// <summary>What an estimate snapshot is taken from.</summary>
/// <param name="PricedOn">The date whose prices apply, on the client's calendar.</param>
public sealed record CostEstimateInput(
    int ClientId,
    int MedicalRequestId,
    int? ClinicId,
    string? ClinicName,
    int? PackageId,
    CoverageType? CoverageType,
    int? CompanySharePercent,
    bool CoverageOverriddenFromPolicy,
    CostPolicyTerms Policy,
    CostEstimateLines Lines,
    DateOnly PricedOn,
    DateTimeOffset At,
    int? By);

/// <summary>
/// When estimate snapshots are taken (C2). Submit takes the first; Approve re-prices and freezes; a clinic change after
/// approval takes a new frozen one with the approved coverage; an approved coverage change splits the frozen prices again;
/// nothing else changes a frozen estimate.
/// </summary>
public static class CostEstimateSnapshots
{
    public static MedicalRequestCostEstimate OnSubmit(CostEstimateInput input, MedicalRequestCostEstimate? current)
    {
        RefuseIfFrozen(current);
        return Take(CostEstimateReason.Submitted, input, current, frozenAt: null);
    }

    public static MedicalRequestCostEstimate OnApprove(CostEstimateInput input, MedicalRequestCostEstimate? current)
    {
        RefuseIfFrozen(current);
        return Take(CostEstimateReason.Approved, input, current, frozenAt: input.At);
    }

    /// <summary>
    /// After approval, Reschedule moved the request to another clinic: priced again at the new clinic, with the coverage,
    /// policy and limit as approved. Null when there is nothing to change (same clinic, or no estimate yet).
    /// </summary>
    public static MedicalRequestCostEstimate? OnClinicChanged(CostEstimateInput input, MedicalRequestCostEstimate? current)
    {
        if (current is null || current.ClinicId == input.ClinicId)
        {
            return null;
        }

        var approved = input with
        {
            CoverageType = current.CoverageType,
            CompanySharePercent = current.CompanySharePercent,
            CoverageOverriddenFromPolicy = current.CoverageOverriddenFromPolicy,
            Policy = new CostPolicyTerms(current.CoveragePolicyId, current.PolicyName, current.PolicyVersion, current.LimitPerRequest),
        };
        return Take(CostEstimateReason.ClinicChanged, approved, current, frozenAt: current.FrozenAt is null ? null : input.At);
    }

    /// <summary>
    /// An edit changed the coverage (request actions, decision 6): the same priced items, policy and limit, split again.
    /// A frozen estimate stays frozen; one still waiting for approval is priced again then, as always. Null without an estimate.
    /// </summary>
    public static MedicalRequestCostEstimate? OnCoverageChanged(
        MedicalRequestCostEstimate? current, CoverageType coverageType, int? companySharePercent, bool overriddenFromPolicy, DateTimeOffset at, int by)
    {
        if (current is null)
        {
            return null;
        }

        var input = new CostEstimateInput(
            current.ClientId,
            current.MedicalRequestId,
            current.ClinicId,
            current.ClinicName,
            current.PackageId,
            coverageType,
            companySharePercent,
            overriddenFromPolicy,
            new CostPolicyTerms(current.CoveragePolicyId, current.PolicyName, current.PolicyVersion, current.LimitPerRequest),
            new CostEstimateLines(
                [.. current.Items.OrderBy(i => i.Position).Select(i =>
                    new CostEstimateLine(i.ItemCode, i.ItemName, i.Kind, i.IsConditional, i.Price, i.PriceListItemId, i.PriceListVersion))],
                current.UnpricedCount),
            current.PricedOn,
            at,
            by);
        var estimate = Take(CostEstimateReason.CoverageChanged, input, current, frozenAt: current.FrozenAt is null ? null : at);
        estimate.Currency = current.Currency;
        return estimate;
    }

    /// <summary>
    /// The start-up backfill's snapshot for a request from before this feature (Q8): taken "at" its approval, or its
    /// submission when it wasn't approved, and frozen at the approval. Its row's own creation time says when it was written.
    /// </summary>
    public static MedicalRequestCostEstimate Backfilled(CostEstimateInput input, DateTimeOffset? approvedAt) =>
        Take(CostEstimateReason.Backfilled, input, null, frozenAt: approvedAt);

    private static void RefuseIfFrozen(MedicalRequestCostEstimate? current)
    {
        if (current?.FrozenAt is not null)
        {
            throw new InvalidOperationException("The estimate was frozen at approval; only a clinic change takes a new one.");
        }
    }

    private static MedicalRequestCostEstimate Take(CostEstimateReason reason, CostEstimateInput input, MedicalRequestCostEstimate? current, DateTimeOffset? frozenAt)
    {
        var split = CostSplitCalculator.Split(
            [.. input.Lines.Lines.Select(l => l.Price)], input.CoverageType, input.CompanySharePercent, input.Policy.LimitPerRequest);
        var estimate = new MedicalRequestCostEstimate
        {
            ClientId = input.ClientId,
            MedicalRequestId = input.MedicalRequestId,
            Sequence = (current?.Sequence ?? 0) + 1,
            Reason = reason,
            TakenAt = input.At,
            TakenBy = input.By,
            PricedOn = input.PricedOn,
            ClinicId = input.ClinicId,
            ClinicName = input.ClinicName,
            PackageId = input.PackageId,
            CoverageType = input.CoverageType,
            CompanySharePercent = input.CoverageType == CoverageType.PartiallyCovered ? input.CompanySharePercent : null,
            CoverageOverriddenFromPolicy = input.CoverageOverriddenFromPolicy,
            CoveragePolicyId = input.Policy.PolicyId,
            PolicyName = input.Policy.Name,
            PolicyVersion = input.Policy.Version,
            LimitPerRequest = input.Policy.LimitPerRequest,
            Total = split.Total,
            CompanyTotal = split.CompanyTotal,
            CrewTotal = split.CrewTotal,
            UnpricedCount = input.Lines.UnpricedCount,
            FrozenAt = frozenAt,
            IsCurrent = true,
            Items = [.. input.Lines.Lines.Select((line, i) => new MedicalRequestCostEstimateItem
            {
                ClientId = input.ClientId,
                Position = i + 1,
                ItemCode = line.ItemCode,
                ItemName = line.ItemName,
                Kind = line.Kind,
                IsConditional = line.IsConditional,
                Price = line.Price,
                CompanyAmount = split.Rows[i].Company,
                CrewAmount = split.Rows[i].Crew,
                PriceListItemId = line.PriceListItemId,
                PriceListVersion = line.PriceListVersion,
            })],
        };
        if (current is not null)
        {
            current.IsCurrent = false;
        }

        return estimate;
    }
}

/// <summary>The configured cost range for the request's purpose (C5).</summary>
public sealed record CostBenchmarkRange(decimal Min, decimal Max);

public sealed record CostInsightView(string Key, string Tone, IReadOnlyDictionary<string, string> Params);

/// <summary>
/// The estimate-only insight rules (C9). Parameters are amounts and percentages as strings, dates and clinic names.
/// The rules that need actual costs come with Part B.
/// </summary>
public static class CostInsightRules
{
    public static IReadOnlyList<CostInsightView> Evaluate(MedicalRequestCostEstimate estimate, CostSplit split, CostBenchmarkRange? benchmark, MedicalRequestCostEstimate? before)
    {
        var items = new List<CostInsightView>();
        switch (split.Status)
        {
            case CoverageStatus.ExceedsLimit:
                items.Add(Insight("exceeds-limit", "danger", ("limit", MoneyRules.Text(estimate.LimitPerRequest ?? 0)), ("amount", MoneyRules.Text(split.WantedCompanyTotal - split.CompanyTotal))));
                break;
            case CoverageStatus.NotCovered:
                items.Add(Insight("self-pay", "warning"));
                break;
            case CoverageStatus.PartiallyCovered:
                items.Add(Insight("covered-partial", "info", ("percent", split.CompanyPercent), ("amount", MoneyRules.Text(split.CrewTotal))));
                break;
            default:
                items.Add(Insight("covered-full", "success", ("percent", split.CompanyPercent)));
                break;
        }

        if (split.CrewTotal == 0 && split.Total > 0)
        {
            items.Add(Insight("no-crew-share", "success"));
        }

        // An incomplete estimate's total is too low to compare.
        if (benchmark is { } range && !estimate.Incomplete && split.Total > 0)
        {
            var bounds = new[] { ("min", MoneyRules.Text(range.Min)), ("max", MoneyRules.Text(range.Max)) };
            items.Add(split.Total > range.Max ? Insight("above-benchmark", "warning", bounds)
                : split.Total < range.Min ? Insight("below-benchmark", "info", bounds)
                : Insight("within-benchmark", "success", bounds));
        }

        if (estimate.UnpricedCount > 0)
        {
            items.Add(Insight("components-unpriced", "warning", ("count", estimate.UnpricedCount.ToString(CultureInfo.InvariantCulture)), ("clinic", estimate.ClinicName ?? "")));
        }

        if (estimate.Reason == CostEstimateReason.ClinicChanged && before is not null)
        {
            items.Add(Insight("estimate-changed", "info",
                ("from", MoneyRules.Text(before.Total)), ("to", MoneyRules.Text(estimate.Total)), ("date", estimate.PricedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        }

        return items;
    }

    private static CostInsightView Insight(string key, string tone, params (string Name, string Value)[] parameters) =>
        new(key, tone, parameters.ToDictionary(p => p.Name, p => p.Value));
}

/// <summary>An amount as the API sends it (C7).</summary>
public sealed record MoneyView(string Amount, string Currency)
{
    public static MoneyView Of(decimal amount, string currency) => new(MoneyRules.Text(amount), currency);
}

public static class CostTabSectionTypes
{
    public const string CostOverview = "costOverview";
    public const string CoverageDetails = "coverageDetails";
    public const string CostBreakdown = "costBreakdown";
    public const string CostDistribution = "costDistribution";
    public const string CostSettlementTracker = "costSettlementTracker";
    public const string CostInsights = "costInsights";

    /// <summary>The one layout's sections (C8).</summary>
    public static readonly IReadOnlyList<string> Default =
        [CostOverview, CoverageDetails, CostBreakdown, CostDistribution, CostSettlementTracker, CostInsights];
}

public static class CostBasis
{
    public const string Estimated = "estimated";
    public const string Actual = "actual";
}

/// <param name="Actual">Part B; null until actual costs exist.</param>
public sealed record CostOverviewSection(
    string Basis,
    MoneyView Estimated,
    MoneyView? Actual,
    DateOnly? ActualAsOf,
    MoneyView Company,
    string CompanyPercent,
    MoneyView Crew,
    string CrewPercent);

public sealed record CostPolicyView(string Name, int? Version);

public sealed record CoverageDetailsSection(
    [property: JsonConverter(typeof(JsonStringEnumConverter<CoverageType>))] CoverageType? CoverageType,
    int? CompanySharePercent,
    bool ChangedFromPolicy,
    CostPolicyView? Policy,
    MoneyView? LimitPerRequest,
    MoneyView? RemainingLimit,
    CoverageStatus Status);

public sealed record CostBreakdownRowView(
    int Position,
    string Item,
    string? Provider,
    bool Conditional,
    MoneyView Estimated,
    MoneyView? Actual,
    MoneyView Company,
    MoneyView Crew);

public sealed record CostBreakdownTotalView(MoneyView Estimated, MoneyView? Actual, MoneyView Company, MoneyView Crew);

public sealed record CostBreakdownSection(string Basis, bool Incomplete, int UnpricedCount, IReadOnlyList<CostBreakdownRowView> Rows, CostBreakdownTotalView Total);

/// <param name="Item">The row's name; empty for the "Other" slice, which the browser names.</param>
/// <param name="Other">The rows after the first three, added up here (Q-M4-1); sent only when true.</param>
public sealed record CostSliceView(
    string Item,
    MoneyView Amount,
    string Percent,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Other = false);

public sealed record CostDistributionSection(string Basis, MoneyView Total, IReadOnlyList<CostSliceView> Slices);

/// <param name="State">As Process Tracking's tracker: completed, current, upcoming or stopped.</param>
/// <param name="Status">The settlement status (Part B); null until then.</param>
public sealed record CostTrackerStepView(string Id, string State, DateTimeOffset? At, string? Status = null);

public sealed record CostSettlementTrackerSection(IReadOnlyList<CostTrackerStepView> Steps);

public sealed record CostInsightsSection(IReadOnlyList<CostInsightView> Items);

public sealed record CostTabSection(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Data,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Error = false);

/// <param name="CrewMemberId">For the access log only; not sent.</param>
public sealed record CostTabView(string Layout, string Basis, string Currency, IReadOnlyList<CostTabSection> Sections, [property: JsonIgnore] int CrewMemberId);

/// <param name="Estimates">Every snapshot of the request, any order.</param>
/// <param name="Benchmark">The purpose's configured range; null when none is set.</param>
public sealed record CostTabFacts(MedicalRequestStage Stage, IReadOnlyList<MedicalRequestCostEstimate> Estimates, CostBenchmarkRange? Benchmark, int CrewMemberId);

/// <summary>
/// The tab's sections (C8), each built on its own: one that throws is sent as an error and the others are unaffected.
/// Without an estimate every section is sent without data (the tab's empty states). Part A: actual costs are null.
/// </summary>
public static class CostTabBuilder
{
    public const string DefaultLayout = "default";

    public static CostTabView Build(CostTabFacts facts)
    {
        var ordered = facts.Estimates.OrderBy(e => e.Sequence).ToList();
        var current = ordered.LastOrDefault(e => e.IsCurrent) ?? ordered.LastOrDefault();
        var currency = current?.Currency ?? Currencies.Php;
        if (current is null)
        {
            return new CostTabView(
                DefaultLayout, CostBasis.Estimated, currency, [.. CostTabSectionTypes.Default.Select(type => new CostTabSection(type, null))], facts.CrewMemberId);
        }

        var before = ordered.LastOrDefault(e => e.Sequence < current.Sequence);
        // Worked out once, inside the sections that need it: if it fails, only they are sent as errors.
        var split = new Lazy<CostSplit>(() => SplitOf(current));
        var sections = CostTabSectionTypes.Default.Select(type => Section(type, () => type switch
        {
            CostTabSectionTypes.CostOverview => Overview(current, split.Value),
            CostTabSectionTypes.CoverageDetails => Coverage(current, split.Value),
            CostTabSectionTypes.CostBreakdown => Breakdown(current, split.Value),
            CostTabSectionTypes.CostDistribution => Distribution(current),
            CostTabSectionTypes.CostSettlementTracker => Tracker(facts.Stage, ordered),
            CostTabSectionTypes.CostInsights => new CostInsightsSection(CostInsightRules.Evaluate(current, split.Value, facts.Benchmark, before)),
            _ => throw new InvalidOperationException($"Unknown section {type}."),
        })).ToList();
        return new CostTabView(DefaultLayout, CostBasis.Estimated, currency, sections, facts.CrewMemberId);
    }

    /// <summary>The split again from the snapshot's own prices and terms: its status and percentages.</summary>
    public static CostSplit SplitOf(MedicalRequestCostEstimate estimate) =>
        CostSplitCalculator.Split(
            [.. estimate.Items.OrderBy(i => i.Position).Select(i => i.Price)], estimate.CoverageType, estimate.CompanySharePercent, estimate.LimitPerRequest);

    private static CostTabSection Section(string type, Func<object> build)
    {
        try
        {
            return new CostTabSection(type, build());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return new CostTabSection(type, null, Error: true);
        }
    }

    private static CostOverviewSection Overview(MedicalRequestCostEstimate e, CostSplit split) => new(
        CostBasis.Estimated,
        MoneyView.Of(e.Total, e.Currency),
        null,
        null,
        MoneyView.Of(e.CompanyTotal, e.Currency),
        split.CompanyPercent,
        MoneyView.Of(e.CrewTotal, e.Currency),
        split.CrewPercent);

    private static CoverageDetailsSection Coverage(MedicalRequestCostEstimate e, CostSplit split) => new(
        e.CoverageType,
        e.CompanySharePercent,
        e.CoverageOverriddenFromPolicy,
        e.PolicyName is { Length: > 0 } name ? new CostPolicyView(name, e.PolicyVersion) : null,
        e.LimitPerRequest is { } limit ? MoneyView.Of(limit, e.Currency) : null,
        split.RemainingLimit is { } remaining ? MoneyView.Of(remaining, e.Currency) : null,
        split.Status);

    private static CostBreakdownSection Breakdown(MedicalRequestCostEstimate e, CostSplit split)
    {
        var rows = e.Items.OrderBy(i => i.Position)
            .Select(i => new CostBreakdownRowView(
                i.Position,
                i.ItemName,
                e.ClinicName,
                i.IsConditional,
                MoneyView.Of(i.Price, e.Currency),
                null,
                MoneyView.Of(i.CompanyAmount, e.Currency),
                MoneyView.Of(i.CrewAmount, e.Currency)))
            .ToList();
        var total = new CostBreakdownTotalView(
            MoneyView.Of(split.Total, e.Currency), null, MoneyView.Of(split.CompanyTotal, e.Currency), MoneyView.Of(split.CrewTotal, e.Currency));
        return new CostBreakdownSection(CostBasis.Estimated, e.Incomplete, e.UnpricedCount, rows, total);
    }

    /// <summary>The chart's colour slots (C12): with more priced rows, the rows after the first three become one "Other" slice.</summary>
    public const int MaxSlices = 4;

    private static CostDistributionSection Distribution(MedicalRequestCostEstimate e)
    {
        var priced = e.Items.OrderBy(i => i.Position).Where(i => i.Price > 0).ToList();
        string Percent(decimal amount) => MoneyRules.PercentText(e.Total == 0 ? 0 : 100m * amount / e.Total);
        var shown = priced.Count > MaxSlices ? priced.Take(MaxSlices - 1).ToList() : priced;
        var slices = shown.Select(i => new CostSliceView(i.ItemName, MoneyView.Of(i.Price, e.Currency), Percent(i.Price))).ToList();
        if (priced.Count > MaxSlices)
        {
            var rest = priced.Skip(MaxSlices - 1).Sum(i => i.Price);
            slices.Add(new CostSliceView("", MoneyView.Of(rest, e.Currency), Percent(rest), Other: true));
        }

        return new CostDistributionSection(CostBasis.Estimated, MoneyView.Of(e.Total, e.Currency), slices);
    }

    /// <summary>Cost Estimated, Coverage Confirmed (at approval), Final Cost and Settlement (Part B: upcoming).</summary>
    private static CostSettlementTrackerSection Tracker(MedicalRequestStage stage, IReadOnlyList<MedicalRequestCostEstimate> ordered)
    {
        var first = ordered[0];
        var confirmed = ordered.FirstOrDefault(e => e.FrozenAt is not null);
        var ended = stage is MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled;
        var coverageState = confirmed is not null ? "completed" : ended ? "stopped" : "current";
        var later = ended ? "stopped" : "upcoming";
        return new CostSettlementTrackerSection(
        [
            new("estimated", "completed", first.TakenAt),
            new("coverage-confirmed", coverageState, confirmed?.FrozenAt),
            new("final-cost", later, null),
            new("settlement", later, null),
        ]);
    }
}

/// <param name="Added">Snapshots written.</param>
/// <param name="WithoutPackage">Requests with nothing to price (no package): they keep the tab's empty state.</param>
public sealed record CostBackfillResult(int Added, int WithoutPackage);

/// <summary>
/// Gives every submitted request with a package and no estimate its snapshot (Q8), with the same reads and calculation
/// as the actions. Only adds what is missing, so running it again changes nothing.
/// </summary>
public interface ICostEstimateBackfill
{
    Task<CostBackfillResult> RunAsync(CancellationToken cancellationToken);
}

/// <summary>Reads the Cost &amp; Coverage tab's data (Module 3). Scoped to the current client by the query filter.</summary>
public interface ICostCoverageStore
{
    /// <summary>Every snapshot of the request with its rows, by sequence; untracked.</summary>
    Task<IReadOnlyList<MedicalRequestCostEstimate>> EstimatesAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The purpose's configured range in that currency (C5); null when none is set.</summary>
    Task<CostBenchmarkRange?> BenchmarkAsync(int purposeId, string currency, CancellationToken cancellationToken);
}

/// <summary>
/// What GET .../cost-coverage found (section 17.3). Not found is a null outcome; both outcomes answer 404, but a
/// refusal (no <c>medical-requests.view-cost</c>) is also written to the access log.
/// </summary>
/// <param name="Tab">The tab; null when <paramref name="Refused"/>.</param>
public sealed record CostCoverageOutcome(CostTabView? Tab, bool Refused)
{
    public static readonly CostCoverageOutcome Refusal = new(null, Refused: true);
}
