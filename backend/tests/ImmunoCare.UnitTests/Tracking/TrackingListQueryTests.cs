using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Tracking;

/// <summary>The hub's and the search's parameters (medical-request-tracking.md, section 4.1).</summary>
public sealed class TrackingListQueryTests
{
    private static readonly DateOnly Today = new(2026, 12, 26);

    private static TrackingListQuery Valid(TrackingListInput input, bool canSeeOutcome = false)
    {
        var errors = new FieldErrors();
        var query = TrackingListQuery.Create(input, canSeeOutcome, Today, errors);
        Assert.True(errors.IsEmpty);
        return query!;
    }

    private static string[] Fields(TrackingListInput input, bool canSeeOutcome = false)
    {
        var errors = new FieldErrors();
        Assert.Null(TrackingListQuery.Create(input, canSeeOutcome, Today, errors));
        return [.. errors.ToDictionary().Keys.Order(StringComparer.Ordinal)];
    }

    private static string[] SearchFields(TrackingSearchInput input)
    {
        var errors = new FieldErrors();
        Assert.Null(TrackingListQuery.Create(input, errors));
        return [.. errors.ToDictionary().Keys.Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void Nothing_IsTheUsersOwn_NewestFirst_TenToAPage()
    {
        var query = Valid(new TrackingListInput());

        Assert.Equal(new TrackingFilter(RequestScope.My), query.Filter);
        Assert.Equal((TrackingSort.Requested, true, 1, 10), (query.Sort, query.Descending, query.Page, query.PageSize));
        Assert.False(query.WithIssues || query.ReadyForDeployment);
    }

    [Theory]
    [InlineData("scheduled", new[] { MedicalRequestStage.Scheduled })]
    [InlineData("closed", new[] { MedicalRequestStage.Rejected, MedicalRequestStage.Cancelled })]
    [InlineData("in-progress", new[] { MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, MedicalRequestStage.InProgress, MedicalRequestStage.ForReview })]
    public void AStatus_IsItsStages(string status, MedicalRequestStage[] stages) =>
        Assert.Equal(stages.Order(), Valid(new TrackingListInput { Status = status }).Filter.Stages!.Order());

    [Theory]
    [InlineData("target", TrackingSort.Target, false)]
    [InlineData("-Crew", TrackingSort.Crew, true)]
    public void ASort_ReadsItsDirection(string sort, TrackingSort expected, bool descending)
    {
        var query = Valid(new TrackingListInput { Sort = sort });
        Assert.Equal((expected, descending), (query.Sort, query.Descending));
    }

    [Fact]
    public void WrongValues_AreNamed_AndNumbersAreNotNames()
    {
        Assert.Equal(["groupBy", "page", "pageSize", "q", "scope", "sort", "status"], Fields(new TrackingListInput
        {
            Scope = "1", Status = "Draft", GroupBy = "ship", Sort = "0", Page = 0, PageSize = 51, Q = "x",
        }));
        Assert.Equal(["from"], Fields(new TrackingListInput { From = Today, To = Today.AddDays(-1) }));
        Assert.Equal(["from", "to"], Fields(new TrackingListInput { From = DateOnly.MinValue, To = DateOnly.MaxValue }));
        Assert.Equal(["sort"], Fields(new TrackingListInput { GroupBy = "crew", Sort = "crew" }));
        Assert.Equal(["preset"], Fields(new TrackingListInput { Preset = QuickTrackPresets.InProgress, Status = "closed" }));
    }

    [Fact]
    public void ReadyForDeployment_IsUnknown_WithoutTheOutcome()
    {
        var input = new TrackingListInput { Preset = QuickTrackPresets.ReadyForDeployment };
        Assert.Equal(["preset"], Fields(input));
        Assert.True(Valid(input, canSeeOutcome: true).ReadyForDeployment);
    }

    [Fact]
    public void ASearch_NeedsBothParts_OrAFilter()
    {
        Assert.Equal(["value"], SearchFields(new TrackingSearchInput()));
        Assert.Equal(["value"], SearchFields(new TrackingSearchInput { By = "crewId" }));
        Assert.Equal(["by"], SearchFields(new TrackingSearchInput { Value = "CR-1" }));
        Assert.Equal(["by"], SearchFields(new TrackingSearchInput { By = "passport", Value = "CR-1" }));

        var errors = new FieldErrors();
        Assert.Equal(
            new TrackingFilter(RequestScope.Accessible, Search: new TrackingSearchTerm(TrackingSearchBy.ClinicRef, "A-1")),
            TrackingListQuery.Create(new TrackingSearchInput { By = "clinicRef", Value = " A-1 " }, errors)!.Filter);
        Assert.Equal(RequestScope.My, TrackingListQuery.Create(new TrackingSearchInput { Mine = true }, errors)!.Filter.Scope);
        Assert.Equal(4, TrackingListQuery.Create(new TrackingSearchInput { ClinicId = 4 }, errors)!.Filter.ClinicId);
        Assert.Equal(new TrackingFilter(RequestScope.Accessible, CrewId: 9), TrackingListQuery.Create(new TrackingSearchInput { CrewId = 9 }, errors)!.Filter);
    }
}
