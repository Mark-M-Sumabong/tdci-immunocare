using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// The Fit-to-Work / Final rules (medical-request-detail.md, section 13): readiness on read (F1, F5), the SLA
/// variance (F7), the required final documents (F4) and the closed statuses (F2).
/// </summary>
public sealed class FinalizationRulesTests
{
    private const string Manila = "Asia/Manila";
    private static readonly DateOnly ValidUntil = new(2027, 12, 15);

    // ---- Readiness (F1, F5) ----

    [Theory]
    [InlineData(MedicalClearance.Cleared, ClearanceReadiness.ReadyForOnboarding)]
    [InlineData(MedicalClearance.ConditionallyCleared, ClearanceReadiness.ReadyWithRestrictions)]
    [InlineData(MedicalClearance.NotCleared, ClearanceReadiness.NotReady)]
    public void TheStoredReadiness_FollowsTheClearance(MedicalClearance clearance, ClearanceReadiness readiness) =>
        Assert.Equal(readiness, FinalizationRules.ReadinessFor(clearance));

    [Fact]
    public void APendingClearance_HasNoReadiness_AndIsNotFinalized()
    {
        Assert.False(FinalizationRules.CanFinalize(MedicalClearance.Pending));
        Assert.Throws<ArgumentOutOfRangeException>(() => FinalizationRules.ReadinessFor(MedicalClearance.Pending));
    }

    [Theory]
    [InlineData(MedicalClearance.Cleared)]
    [InlineData(MedicalClearance.ConditionallyCleared)]
    public void ValidUntil_IsTheLastValidDay_ExpiredTheDayAfter(MedicalClearance clearance)
    {
        Assert.NotEqual(ClearanceReadiness.Expired, ClearanceReadinessResolver.Resolve(clearance, ValidUntil, ValidUntil));
        Assert.Equal(ClearanceReadiness.Expired, ClearanceReadinessResolver.Resolve(clearance, ValidUntil, ValidUntil.AddDays(1)));
    }

    [Fact]
    public void NotCleared_NeverExpires()
    {
        Assert.Equal(ClearanceReadiness.NotReady, ClearanceReadinessResolver.Resolve(MedicalClearance.NotCleared, null, ValidUntil.AddYears(5)));
    }

    [Fact]
    public void Expiry_IsOnTheClientsClock_NotUtc()
    {
        // 16 December 00:30 in Manila is still 15 December in UTC.
        var justAfterMidnightManila = new DateTimeOffset(2027, 12, 15, 16, 30, 0, TimeSpan.Zero);
        var justBeforeMidnightManila = new DateTimeOffset(2027, 12, 15, 15, 30, 0, TimeSpan.Zero);

        Assert.Equal(ClearanceReadiness.Expired,
            ClearanceReadinessResolver.Resolve(MedicalClearance.Cleared, ValidUntil, Manila, justAfterMidnightManila));
        Assert.Equal(ClearanceReadiness.ReadyForOnboarding,
            ClearanceReadinessResolver.Resolve(MedicalClearance.Cleared, ValidUntil, Manila, justBeforeMidnightManila));
    }

    [Fact]
    public void TheBrowsersCodes_AreKebabCase()
    {
        Assert.Equal(
            ["ready-for-onboarding", "ready-with-restrictions", "not-ready", "expired"],
            Enum.GetValues<ClearanceReadiness>().Select(ClearanceReadinessResolver.Code));
        Assert.Equal(
            ["cleared", "cleared-with-restrictions", "not-cleared"],
            new[] { MedicalClearance.Cleared, MedicalClearance.ConditionallyCleared, MedicalClearance.NotCleared }.Select(ClearanceReadinessResolver.FinalStatus));
    }

    // ---- SLA variance (F7) ----

    [Theory]
    [InlineData(2.6, 3, -0.4, 13)]
    [InlineData(3.6, 3, 0.6, 20)]
    [InlineData(5.0, 5, 0.0, 0)]
    [InlineData(4.3, 7, -2.7, 39)]
    [InlineData(0.5, 8, -7.5, 94)]
    public void TheVariance_IsActualMinusTarget_WithAWholePercent(double actual, int target, double variance, int percent)
    {
        var result = SlaVarianceCalculator.Calculate((decimal)actual, target);

        Assert.Equal(new SlaVariance((decimal)actual, (decimal)variance, percent), result);
    }

    [Fact]
    public void ThePercent_RoundsHalfAwayFromZero()
    {
        // ±1.0 / 8 = 12.5 % → 13 both ways, never banker's 12.
        Assert.Equal(13, SlaVarianceCalculator.Calculate(9.0m, 8)!.VariancePercent);
        Assert.Equal(13, SlaVarianceCalculator.Calculate(7.0m, 8)!.VariancePercent);
    }

    [Fact]
    public void WithoutAFinalTurnaround_ThereIsNoVariance()
    {
        Assert.Null(SlaVarianceCalculator.Calculate(null, 5));
    }

    // ---- Final documents (F4) ----

    private static readonly FinalRequirementFacts[] Rows =
    [
        new(2, null, "CERT", "Certificate", ClearedOnly: true),
        new(2, null, "FTW", "Assessment", ClearedOnly: false),
        new(null, 7, "FTW", "Assessment", ClearedOnly: false),
        new(null, 7, "XRAY", "X-ray Film", ClearedOnly: false),
        new(3, null, "OTHER", "Other purpose", ClearedOnly: false),
        new(2, 8, "BOTH", "Purpose and another package", ClearedOnly: false),
    ];

    [Fact]
    public void ARequestNeeds_TheUnionOfItsPurposesAndItsPackagesRows_EachTypeOnce()
    {
        var required = FinalDocuments.Evaluate(Rows, purposeId: 2, packageId: 7, MedicalClearance.Cleared, []);

        Assert.Equal(["CERT", "FTW", "XRAY"], required.Select(r => r.DocumentType.Code));
        Assert.All(required, r => Assert.False(r.Met));
    }

    [Fact]
    public void AClearedOnlyRow_IsNotNeeded_ForNotCleared()
    {
        var required = FinalDocuments.Evaluate(Rows, purposeId: 2, packageId: null, MedicalClearance.NotCleared, []);

        Assert.Equal(["FTW"], required.Select(r => r.DocumentType.Code));
    }

    [Fact]
    public void ADocumentIsFinal_WhenLinked_OrUploadedDuringResultsAndClearance()
    {
        Assert.True(FinalDocuments.IsFinal(true, DocumentStage.MedicalExamination));
        Assert.True(FinalDocuments.IsFinal(false, DocumentStage.ResultsClearance));
        Assert.False(FinalDocuments.IsFinal(false, DocumentStage.MedicalExamination));
        Assert.False(FinalDocuments.IsFinal(false, DocumentStage.RequestCreation));
    }

    [Fact]
    public void ARequirement_IsMetByTheLatestFinalDocumentOfItsType()
    {
        FinalDocumentState[] documents =
        [
            new(10, "FTW", DocumentStage.ResultsClearance, false),
            new(12, "FTW", DocumentStage.ResultsClearance, false),
            new(14, "FTW", DocumentStage.MedicalExamination, false),
            new(15, "CERT", DocumentStage.MedicalExamination, true),
        ];

        var required = FinalDocuments.Evaluate(Rows, purposeId: 2, packageId: null, MedicalClearance.ConditionallyCleared, documents);

        Assert.Equal([("CERT", true, (int?)15), ("FTW", true, 12)], required.Select(r => (r.DocumentType.Code, r.Met, r.DocumentId)));
    }

    [Fact]
    public void TheRequirementEntity_AppliesWhenEachFieldItSetsMatches()
    {
        Assert.True(new FinalDocumentRequirement { PurposeId = 2 }.AppliesTo(2, 7));
        Assert.True(new FinalDocumentRequirement { PackageId = 7 }.AppliesTo(5, 7));
        Assert.False(new FinalDocumentRequirement { PurposeId = 2, PackageId = 8 }.AppliesTo(2, 7));
        Assert.False(new FinalDocumentRequirement { PurposeId = 2, IsActive = false }.AppliesTo(2, 7));
    }

    // ---- Closed (F2) and the receiving team (F6) ----

    [Theory]
    [InlineData(MedicalRequestStage.Completed, true)]
    [InlineData(MedicalRequestStage.Rejected, true)]
    [InlineData(MedicalRequestStage.Cancelled, true)]
    [InlineData(MedicalRequestStage.Draft, false)]
    [InlineData(MedicalRequestStage.PendingApproval, false)]
    [InlineData(MedicalRequestStage.ForReview, false)]
    public void Closed_IsCompletedRejectedOrCancelled(MedicalRequestStage stage, bool closed) =>
        Assert.Equal(closed, ClosedRequests.IsClosed(stage));

    [Fact]
    public void TheRefusalDetail_HasIdsOnly()
    {
        Assert.Equal("request 1949: check-in refused, request-closed", ClosedRequests.Refusal(1949, "check-in"));
    }

    [Fact]
    public void TheReceivingTeam_DefaultsToPlanningAndDeployment()
    {
        Assert.Equal("Planning & Deployment", ReceivingTeams.Of(null));
        Assert.Equal("Planning & Deployment", ReceivingTeams.Of("  "));
        Assert.Equal("Fleet Crewing", ReceivingTeams.Of(" Fleet Crewing "));
    }
}
