using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// A client's default coverage for medical requests: for one purpose, or for every purpose when
/// <see cref="PurposeId"/> is null. It preselects Step 2's coverage; the user may choose otherwise, which is
/// recorded on the request (<see cref="MedicalRequest.CoverageOverriddenFromPolicy"/>). At most one active policy
/// per client and purpose. TODO(coverage-policy): rules per crew member (contract type, rank) once that data exists.
/// </summary>
public sealed class CoveragePolicy : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    /// <summary>The purpose this policy is for; null for the client's default.</summary>
    public int? PurposeId { get; set; }

    public CoverageType CoverageType { get; set; }

    /// <summary>The company's share in percent (1–99); only for <see cref="Medical.CoverageType.PartiallyCovered"/>.</summary>
    public int? CompanySharePercent { get; set; }

    public bool IsActive { get; set; } = true;

    public const int NameMaxLength = 200;

    /// <summary>
    /// The policy's name, e.g. "Company Medical (PEME)" (medical-request-cost-tab.md, C3). Rows from before the Cost
    /// &amp; Coverage tab were named after their type by the migration (<see cref="DefaultName"/>).
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>1, 2, …: a change is a new row with the next version, and the old row is deactivated.</summary>
    public int Version { get; set; } = 1;

    /// <summary>The most the company pays per request; null for no limit. Never floating point.</summary>
    public decimal? LimitPerRequest { get; set; }

    public string Currency { get; set; } = Currencies.Php;

    /// <summary>The name given to a policy that has none: its type in words.</summary>
    public static string DefaultName(CoverageType type) => type switch
    {
        CoverageType.CompanyCovered => "Company Covered",
        CoverageType.PartiallyCovered => "Partially Covered",
        _ => "Self Pay",
    };

    /// <summary>The policy that applies to a purpose: the purpose's own active policy, else the client's default, else none.</summary>
    public static CoveragePolicy? Resolve(IEnumerable<CoveragePolicy> clientPolicies, int purposeId)
    {
        var active = clientPolicies.Where(p => p.IsActive).ToList();
        return active.FirstOrDefault(p => p.PurposeId == purposeId) ?? active.FirstOrDefault(p => p.PurposeId is null);
    }
}
