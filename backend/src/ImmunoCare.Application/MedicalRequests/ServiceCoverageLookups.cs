namespace ImmunoCare.Application.MedicalRequests;

/// <summary>A card in "Select Medical Service(s)".</summary>
public sealed record ServiceTypeOption(int Id, string Code, string Name, string? Description, bool RequiresOtherText);

/// <summary>An option in "Select Procedure / Package".</summary>
public sealed record PackageOption(int Id, string Code, string Name, IReadOnlyList<int> ServiceTypeIds);

/// <summary>One line of "Package Inclusions"; <see cref="Conditional"/> is "if required".</summary>
public sealed record PackageInclusionView(string Name, bool Conditional);

/// <summary>A package with what it includes (GET .../lookups/packages/{id}).</summary>
public sealed record PackageDetails(
    int Id,
    string Code,
    string Name,
    string? Description,
    int? PurposeId,
    IReadOnlyList<int> ServiceTypeIds,
    IReadOnlyList<PackageInclusionView> Inclusions);

/// <summary>A validated package list query (GET .../lookups/packages?serviceTypeIds=&amp;purposeId=).</summary>
public sealed record PackageQuery(IReadOnlyList<int> ServiceTypeIds, int PurposeId)
{
    public const int MaxServiceTypes = 20;

    /// <summary>Checks the query parameters; returns the query when they are valid, else null.</summary>
    public static PackageQuery? Create(IReadOnlyList<int>? serviceTypeIds, int? purposeId, FieldErrors errors)
    {
        var ids = (serviceTypeIds ?? []).Distinct().ToList();
        if (ids.Any(id => id <= 0) || ids.Count > MaxServiceTypes)
        {
            errors.Add(ServiceCoverageFields.ServiceTypeIds, ServiceCoverageValidator.ServiceUnavailable);
        }

        if (purposeId is not > 0)
        {
            errors.Add(ServiceCoverageFields.PurposeId, MedicalRequestDraftValidator.ChoosePurpose);
        }

        return errors.IsEmpty ? new PackageQuery(ids, purposeId!.Value) : null;
    }
}

/// <summary>
/// The choices Step 2 offers, all within the current client. Implemented in Infrastructure (Module 2).
/// </summary>
public interface IServiceCoverageLookups
{
    /// <summary>Active service types, by sort order.</summary>
    Task<IReadOnlyList<ServiceTypeOption>> ListServiceTypesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The packages valid for the selection (see <see cref="Domain.Medical.MedicalPackage.IsValidFor"/>), by sort
    /// order. Empty when no service is selected.
    /// </summary>
    Task<IReadOnlyList<PackageOption>> ListPackagesAsync(PackageQuery query, CancellationToken cancellationToken);

    /// <summary>The package with its inclusions; null when it doesn't exist in the client.</summary>
    Task<PackageDetails?> GetPackageAsync(int packageId, CancellationToken cancellationToken);

    /// <summary>
    /// The coverage policy for the purpose; null when the crew member or purpose isn't visible in the client (404).
    /// The crew member isn't used yet: TODO(coverage-policy).
    /// </summary>
    Task<CoverageDefaultView?> GetCoverageDefaultAsync(int crewMemberId, int purposeId, CancellationToken cancellationToken);
}
