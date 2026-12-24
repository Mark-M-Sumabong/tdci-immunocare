using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

// The Cost & Coverage tab (medical-request-cost-tab.md): clinic price lists, the request's estimate snapshots and the
// cost benchmark. Money is decimal, stored as numeric(18,2) with a currency; never floating point (section 17.1).

/// <summary>Currencies; only pesos so far (multi-currency conversion is out of scope).</summary>
public static class Currencies
{
    public const string Php = "PHP";

    public const int CodeLength = 3;
}

/// <summary>What a price-list item prices (C1).</summary>
public enum PriceListItemKind
{
    /// <summary>A package bundle covering several of its inclusions.</summary>
    Bundle,

    /// <summary>One package inclusion on its own.</summary>
    Inclusion,
}

/// <summary>
/// One priced item on a clinic's price list, in one version (C1). A price change is a new version from a date; versions
/// of an item code never overlap and are never edited. Development seed prices are for business review (C3.1).
/// </summary>
public sealed class ClinicPriceListItem : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 50;
    public const int NameMaxLength = 200;

    public int ClientId { get; set; }

    public int ClinicId { get; set; }

    /// <summary>Unique per clinic across versions, e.g. <c>PEME-BASIC</c>.</summary>
    public required string ItemCode { get; set; }

    public required string ItemName { get; set; }

    public PriceListItemKind Kind { get; set; }

    /// <summary>The package this item belongs to.</summary>
    public int PackageId { get; set; }

    /// <summary>The inclusion priced, for <see cref="PriceListItemKind.Inclusion"/>; null for a bundle.</summary>
    public int? InclusionId { get; set; }

    public decimal Price { get; set; }

    public string Currency { get; set; } = Currencies.Php;

    /// <summary>The first day this version applies, on the client's calendar.</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>The first day it no longer applies (exclusive); null while current.</summary>
    public DateOnly? EffectiveTo { get; set; }

    public int Version { get; set; } = 1;

    /// <summary>The order of the clinic's items in an estimate (bundles first among equals).</summary>
    public int SortOrder { get; set; }

    /// <summary>A bundle's inclusions; empty for an inclusion item.</summary>
    public List<ClinicPriceListItemInclusion> CoveredInclusions { get; set; } = [];

    public bool IsEffectiveOn(DateOnly date) => EffectiveFrom <= date && (EffectiveTo is null || date < EffectiveTo);
}

/// <summary>An inclusion a bundle covers (inclusions have no code, so by id).</summary>
public sealed class ClinicPriceListItemInclusion : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int PriceListItemId { get; set; }

    public int InclusionId { get; set; }
}

/// <summary>Why an estimate snapshot was taken (C2).</summary>
public enum CostEstimateReason
{
    Submitted,
    Approved,
    ClinicChanged,
    Backfilled,

    /// <summary>An edit changed the coverage: the same prices, split again (request actions, decision 6).</summary>
    CoverageChanged,
}

/// <summary>
/// A request's cost estimate at one moment (C2): taken at Submit, re-priced and frozen at Approve, and taken again when
/// Reschedule moves it to another clinic or an edit changes the coverage. Append-only; <see cref="IsCurrent"/> marks the latest. It keeps the policy's
/// name, version and limit as they were, so a later policy change never alters it.
/// </summary>
public sealed class MedicalRequestCostEstimate : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    /// <summary>1, 2, … per request.</summary>
    public int Sequence { get; set; }

    public CostEstimateReason Reason { get; set; }

    public DateTimeOffset TakenAt { get; set; }

    /// <summary>Who caused it (the submitter, approver or scheduler); null for the backfill.</summary>
    public int? TakenBy { get; set; }

    /// <summary>The date whose prices were used, on the client's calendar.</summary>
    public DateOnly PricedOn { get; set; }

    public int? ClinicId { get; set; }

    /// <summary>The clinic's name when taken: the rows' provider.</summary>
    public string? ClinicName { get; set; }

    public int? PackageId { get; set; }

    public CoverageType? CoverageType { get; set; }

    public int? CompanySharePercent { get; set; }

    public bool CoverageOverriddenFromPolicy { get; set; }

    public int? CoveragePolicyId { get; set; }

    public string? PolicyName { get; set; }

    public int? PolicyVersion { get; set; }

    /// <summary>The policy's limit per request when taken; null for no limit.</summary>
    public decimal? LimitPerRequest { get; set; }

    public string Currency { get; set; } = Currencies.Php;

    public decimal Total { get; set; }

    public decimal CompanyTotal { get; set; }

    public decimal CrewTotal { get; set; }

    /// <summary>Inclusions of the package with no price at the clinic (C1): the estimate is incomplete when above 0.</summary>
    public int UnpricedCount { get; set; }

    public bool Incomplete => UnpricedCount > 0 || ClinicId is null;

    /// <summary>Set from approval on: the estimate no longer follows price changes.</summary>
    public DateTimeOffset? FrozenAt { get; set; }

    public bool IsCurrent { get; set; } = true;

    public List<MedicalRequestCostEstimateItem> Items { get; set; } = [];
}

/// <summary>One row of an estimate: a priced item with its split (C4).</summary>
public sealed class MedicalRequestCostEstimateItem : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int EstimateId { get; set; }

    /// <summary>1, 2, … in table order; the limit is used up in this order (C4).</summary>
    public int Position { get; set; }

    public required string ItemCode { get; set; }

    public required string ItemName { get; set; }

    public PriceListItemKind Kind { get; set; }

    /// <summary>Priced in case it is needed ("If required", Q2).</summary>
    public bool IsConditional { get; set; }

    public decimal Price { get; set; }

    public decimal CompanyAmount { get; set; }

    public decimal CrewAmount { get; set; }

    public int? PriceListItemId { get; set; }

    public int? PriceListVersion { get; set; }
}

/// <summary>The configured cost range for a purpose (C5); development seed for business review.</summary>
public sealed class ClientCostBenchmark : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int PurposeId { get; set; }

    public decimal MinAmount { get; set; }

    public decimal MaxAmount { get; set; }

    public string Currency { get; set; } = Currencies.Php;
}
