namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// "AI Insights – Package Recommendation" (GET .../recommendations/package). <see cref="Package"/> is null, and the
/// lists empty, when no rule applies: the panel's empty state.
/// </summary>
/// <param name="ServiceTypeIds">The services "Apply recommendation" selects: the package's own.</param>
public sealed record PackageRecommendation(
    NamedReference? Package,
    IReadOnlyList<int> ServiceTypeIds,
    string? Explanation,
    IReadOnlyList<RecommendationItem> Highlights)
{
    public static readonly PackageRecommendation None = new(null, [], null, []);
}

/// <summary>
/// The package recommendation for a crew member, purpose and (optionally) deployment. Null when one of them isn't
/// visible in the client, or the deployment isn't the crew member's (the API answers 404). Implemented in
/// Infrastructure (Module 2) on top of <see cref="PackageRecommendationRules"/>.
/// </summary>
public interface IPackageRecommendations
{
    Task<PackageRecommendation?> GetAsync(int crewMemberId, int purposeId, int? deploymentId, CancellationToken cancellationToken);
}

/// <summary>
/// TODO(recommendations): fixed rules per purpose code until real recommendations exist (the vessel's flag state,
/// the crew member's history, company policy). The crew member and deployment are already part of the API, so the
/// real version needs no contract change.
/// </summary>
public static class PackageRecommendationRules
{
    public const string SeafarerExplanation = "This package meets STCW and common flag state requirements for your deployment type.";

    private static readonly IReadOnlyList<RecommendationItem> SeafarerHighlights =
    [
        new("compliant", "Complete and compliant for seafarer onboarding"),
        new("turnaround", "Typical turnaround: 2–4 working days"),
        new("coverage", "Covers required exams, tests and certification"),
    ];

    /// <summary>The code of the package recommended for a purpose, or null when there is no rule.</summary>
    public static string? PackageCodeFor(string purposeCode) =>
        purposeCode.Trim().ToUpperInvariant() switch
        {
            StandardLookups.PemeCode => StandardServiceCoverage.SeafarerPemePackageCode,
            _ => null,
        };

    /// <summary>
    /// The recommendation for the recommended package, as the store found it (null when it doesn't exist or is
    /// inactive in the client: no recommendation).
    /// </summary>
    public static PackageRecommendation For(PackageOption? package) =>
        package is null
            ? PackageRecommendation.None
            : new PackageRecommendation(new NamedReference(package.Id, package.Name), package.ServiceTypeIds, SeafarerExplanation, SeafarerHighlights);
}
