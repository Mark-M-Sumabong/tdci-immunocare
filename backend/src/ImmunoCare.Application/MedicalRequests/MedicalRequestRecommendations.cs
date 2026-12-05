namespace ImmunoCare.Application.MedicalRequests;

/// <param name="Code">Stable key; the frontend shows its own translated text for it.</param>
/// <param name="Text">English fallback.</param>
public sealed record RecommendationItem(string Code, string Text);

/// <summary>The "AI Assist – ImmunoCare" panel (GET .../recommendations).</summary>
/// <param name="PackageAvailable">Whether "View Recommended Package" can open a package (needs Step 2).</param>
public sealed record Recommendation(string Basis, IReadOnlyList<RecommendationItem> Items, bool PackageAvailable);

/// <summary>
/// Recommendations for a crew member and purpose. Null when the crew member or purpose is not visible in the
/// client (the API answers 404). Implemented in Infrastructure (Module 2) on top of <see cref="RecommendationRules"/>.
/// </summary>
public interface IMedicalRequestRecommendations
{
    Task<Recommendation?> GetAsync(int crewMemberId, int purposeId, CancellationToken cancellationToken);
}

/// <summary>
/// TODO(recommendations): fixed rules per purpose code until real recommendations exist (company policy, the
/// vessel's flag state, the crew member's history). The answer depends only on the purpose; the crew member is
/// already part of the API so the real version needs no contract change.
/// </summary>
public static class RecommendationRules
{
    public const string Basis = "Recommended based on company & flag state requirements";

    private static readonly RecommendationItem Coverage = new("coverage", "Coverage & entitlement (Company Policy)");
    private static readonly RecommendationItem Clinics = new("clinics", "Suggested accredited clinics (nearest to crew)");

    public static Recommendation For(string purposeCode)
    {
        IReadOnlyList<RecommendationItem> items = purposeCode.Trim().ToUpperInvariant() switch
        {
            "PEME" => [new("procedures", "Required PEME procedures and tests"), Coverage, Clinics, Turnaround(2, 4)],
            "FIT-TO-WORK" => [new("procedures", "Fit-to-work assessment and clearance"), Coverage, Clinics, Turnaround(1, 3)],
            "PERIODIC" => [new("procedures", "Periodic medical examination tests"), Coverage, Clinics, Turnaround(2, 4)],
            "VACCINATION" => [new("procedures", "Required vaccinations for the flag state and route"), Coverage, Clinics, Turnaround(1, 2)],
            "DIAGNOSTIC" => [new("procedures", "Requested diagnostic tests"), Coverage, Clinics, Turnaround(2, 5)],
            _ => [],
        };
        return new Recommendation(Basis, items, PackageAvailable: false);
    }

    private static RecommendationItem Turnaround(int minDays, int maxDays) =>
        new("turnaround", $"Estimated turnaround time: {minDays}–{maxDays} working days");
}
