using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Deployments;

namespace ImmunoCare.UnitTests.MedicalRequests;

public sealed class MedicalRequestLookupTests
{
    [Fact]
    public void CrewSearch_Defaults_ToTheFirstPageOf20()
    {
        var errors = new FieldErrors();

        var search = CrewSearch.Create("  santos ", null, null, errors);

        Assert.Equal(new CrewSearch("santos", 1, 20), search);
        Assert.Equal(new CrewSearch(null, 1, 20), CrewSearch.Create("   ", null, null, errors));
    }

    [Fact]
    public void CrewSearch_RefusesBadParameters_UnderTheirKeys()
    {
        var errors = new FieldErrors();

        Assert.Null(CrewSearch.Create(new string('x', 101), 0, 51, errors));
        Assert.Equal(
            new[] { MedicalRequestFields.Page, MedicalRequestFields.PageSize, MedicalRequestFields.Search }.Order(),
            errors.ToDictionary().Keys.Order());
    }

    [Fact]
    public void CrewMembers_AreNamed_FamilyNameFirst_WithTheirCrewId() =>
        Assert.Equal("Santos, Jhiron (Crew ID: CRW-01458)", MedicalRequestDisplay.CrewMember("Santos ", " Jhiron", "CRW-01458"));

    [Theory]
    [InlineData(DeploymentStatus.Planned, "MV Ocean Star / Joining – Mar 15, 2026")]
    [InlineData(DeploymentStatus.Onboard, "MV Ocean Star / Onboard since – Mar 15, 2026")]
    public void Deployments_AreNamed_ByVesselAndJoiningDate(DeploymentStatus status, string expected) =>
        Assert.Equal(expected, MedicalRequestDisplay.Deployment("MV Ocean Star", status, new DateOnly(2026, 3, 15)));

    [Fact]
    public void Recommendations_ForPeme_ListTheFourChecks()
    {
        var recommendation = RecommendationRules.For("peme");

        Assert.Equal(["procedures", "coverage", "clinics", "turnaround"], recommendation.Items.Select(i => i.Code));
        Assert.Equal("Estimated turnaround time: 2–4 working days", recommendation.Items[^1].Text);
        Assert.False(recommendation.PackageAvailable);
    }

    [Fact]
    public void Recommendations_ForAnUnknownPurpose_AreEmpty() => Assert.Empty(RecommendationRules.For("OTHER").Items);
}
