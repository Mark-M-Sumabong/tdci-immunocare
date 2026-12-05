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

    /// <summary>The policy that applies to a purpose: the purpose's own active policy, else the client's default, else none.</summary>
    public static CoveragePolicy? Resolve(IEnumerable<CoveragePolicy> clientPolicies, int purposeId)
    {
        var active = clientPolicies.Where(p => p.IsActive).ToList();
        return active.FirstOrDefault(p => p.PurposeId == purposeId) ?? active.FirstOrDefault(p => p.PurposeId is null);
    }
}
