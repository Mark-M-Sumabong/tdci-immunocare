using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>Where a coverage default comes from: the purpose's own policy or the client's default.</summary>
public enum CoveragePolicySource
{
    Purpose,

    Client,
}

/// <summary>The client's coverage policy for a purpose, as Step 2 preselects it.</summary>
public sealed record CoverageDefault(CoverageType CoverageType, int? CompanySharePercent, CoveragePolicySource Source)
{
    /// <summary>The policy that applies to a purpose, from the client's policies (see <see cref="CoveragePolicy.Resolve"/>).</summary>
    public static CoverageDefault? From(IEnumerable<CoveragePolicy> clientPolicies, int purposeId) =>
        CoveragePolicy.Resolve(clientPolicies, purposeId) is { } policy
            ? new CoverageDefault(
                policy.CoverageType,
                policy.CoverageType == CoverageType.PartiallyCovered ? policy.CompanySharePercent : null,
                policy.PurposeId is null ? CoveragePolicySource.Client : CoveragePolicySource.Purpose)
            : null;
}

/// <summary>GET .../coverage-default: all null when no policy applies (no preselection, no hint).</summary>
public sealed record CoverageDefaultView(
    [property: JsonConverter(typeof(JsonStringEnumConverter<CoverageType>))] CoverageType? CoverageType,
    int? CompanySharePercent,
    string? Source)
{
    public static readonly CoverageDefaultView None = new(null, null, null);

    public static CoverageDefaultView Of(CoverageDefault? policy) =>
        policy is null
            ? None
            : new(policy.CoverageType, policy.CompanySharePercent, policy.Source == CoveragePolicySource.Purpose ? "purpose" : "client");
}

/// <summary>A selected service as GET .../drafts/{id} shows it.</summary>
public sealed record SelectedServiceView(int ServiceTypeId, string Code, string Name);

/// <summary>
/// Step 2's part of GET .../drafts/{id} (section 11.5). Names are shown even for lookups deactivated since saving.
/// </summary>
/// <param name="ServiceCoverageComplete">Step 2 passes the advance rules, so a reopened draft can mark it as done.</param>
public sealed record ServiceCoverageView(
    IReadOnlyList<SelectedServiceView> Services,
    string? OtherServiceText,
    NamedReference? Package,
    [property: JsonConverter(typeof(JsonStringEnumConverter<CoverageType>))] CoverageType? CoverageType,
    int? CompanySharePercent,
    bool CoverageOverriddenFromPolicy,
    bool ServiceCoverageComplete)
{
    public static readonly ServiceCoverageView Empty = new([], null, null, null, null, false, false);
}

/// <summary>
/// Saves Step 2 of a draft (PUT .../drafts/{id}/service-coverage; permission medical-requests.create). Implemented
/// by <see cref="ServiceCoverageDraftService"/>; the data access is behind <see cref="IServiceCoverageStore"/>.
/// </summary>
public interface IServiceCoverageDrafts
{
    /// <summary>Replaces Step 2's values, checked in the input's mode. <see cref="ServiceCoverageInput.Version"/> is required.</summary>
    Task<DraftSaveResult> UpdateAsync(int draftId, ServiceCoverageInput input, CancellationToken cancellationToken);

    /// <summary>Step 2's part of GET .../drafts/{id}; null when the draft isn't visible.</summary>
    Task<ServiceCoverageView?> GetAsync(int draftId, CancellationToken cancellationToken);
}

/// <summary>
/// Data access for Step 2, always within the current client and limited to the current user's own drafts.
/// Implemented in Infrastructure (Module 2).
/// </summary>
public interface IServiceCoverageStore
{
    /// <summary>The facts the rules need; null when the draft doesn't exist in the client or is another user's.</summary>
    Task<ServiceCoverageFacts?> GetFactsAsync(int draftId, ParsedServiceCoverage parsed, CancellationToken cancellationToken);

    /// <summary>Saves the values if the draft still has <paramref name="version"/>.</summary>
    Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ServiceCoverageDetails details, CancellationToken cancellationToken);

    /// <summary>Step 2's part of the draft view; null when the draft isn't visible.</summary>
    Task<ServiceCoverageView?> GetViewAsync(int draftId, CancellationToken cancellationToken);
}

/// <summary>Runs the Step 2 rules in the requested mode, then hands valid values to the store.</summary>
public sealed class ServiceCoverageDraftService(IServiceCoverageStore store) : IServiceCoverageDrafts
{
    public async Task<DraftSaveResult> UpdateAsync(int draftId, ServiceCoverageInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var parsed = ServiceCoverageValidator.CheckShape(input, errors);
        if (parsed is null)
        {
            return DraftSaveResult.Invalid(errors);
        }

        var facts = await store.GetFactsAsync(draftId, parsed, cancellationToken);
        if (facts is null)
        {
            return new DraftSaveResult(DraftSaveOutcome.NotFound);
        }

        var details = ServiceCoverageValidator.Check(parsed, facts, errors);
        if (details is null)
        {
            return DraftSaveResult.Invalid(errors);
        }

        var outcome = await store.UpdateAsync(draftId, input.Version!.Value, details, cancellationToken);
        return new DraftSaveResult(outcome.Outcome, outcome.Saved);
    }

    public Task<ServiceCoverageView?> GetAsync(int draftId, CancellationToken cancellationToken) =>
        store.GetViewAsync(draftId, cancellationToken);
}
