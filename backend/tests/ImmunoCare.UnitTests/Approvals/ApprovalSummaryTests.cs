using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.Application.Approvals.ApprovalCheckReasons;
using static ImmunoCare.Application.Approvals.ApprovalCheckState;
using static ImmunoCare.UnitTests.Approvals.ApprovalsTestData;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>Every check of the Approval Summary, and what they suggest (Part 3, decision 3).</summary>
public sealed class ApprovalSummaryTests
{
    private static readonly DateOnly Today = new(2026, 12, 29);

    private static readonly OpeningInterval[] Hours = [new(new(8, 0), new(17, 0))];

    private static readonly ClinicFacts Clinic = new(
        3, "MetroHealth", "Manila", IsActive: true, IsAccredited: true, [1, 2],
        new ClinicCalendarFacts(
            "Asia/Manila", 60, 2,
            new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>> { [DayOfWeek.Tuesday] = Hours, [DayOfWeek.Wednesday] = Hours },
            new HashSet<DateOnly>()));

    private static readonly CoverageDefault Policy = new(CoverageType.CompanyCovered, null, default);

    /// <summary>A PEME that passes everything.</summary>
    private static readonly ApprovalSummaryFacts Good = new(
        1, 5, MedicalRequestStage.PendingApproval, Requester, 401, CrewActive: true, StandardLookups.PemeCode, HasDepartment: true, [1], DeploymentStatus.Planned,
        new DateOnly(2027, 3, 1), CoverageType.CompanyCovered, null, Policy, Clinic, new DateOnly(2026, 12, 30), new TimeOnly(9, 0), 0,
        [Requirement(1)], [Document(1, DocumentVerificationStatus.Verified)], null);

    private static RequirementData Requirement(int type, RequirementLevel level = RequirementLevel.Required) => new(
        type, type, $"Document {type}", DocumentSensitivity.Standard, level, null, RequirementApplicability.Applies, null, null, null, null, type, 1);

    private static ReviewDocumentData Document(int type, DocumentVerificationStatus status) => new(
        10 + type, "file.pdf", type, $"Document {type}", "application/pdf", 1, DocumentStage.RequestCreation, DocumentSensitivity.Standard, Requester, At(12, 28, 9), status,
        null, null, null, null, null, null, false, 1);

    private static ApprovalSummaryView Evaluate(ApprovalSummaryFacts facts, bool canSeeOutcome = true) =>
        ApprovalSummaryRules.Evaluate(facts, canSeeOutcome, Today, Now);

    private static (ApprovalCheckState State, string Reason) Check(ApprovalSummaryFacts facts, string key)
    {
        var check = Evaluate(facts).Checks.Single(c => c.Key == key);
        return (check.State, check.Reason);
    }

    [Fact]
    public void EverythingPassing_SuggestsApproving_AtLowRisk()
    {
        var summary = Evaluate(Good);

        Assert.Equal(["request-information", "clinic", "crew", "duplicate", "medical-due", "coverage", "appointment", "documents"], summary.Checks.Select(c => c.Key));
        Assert.All(summary.Checks, c => Assert.Equal(Pass, c.State));
        Assert.Equal((SuggestedDecision.Approve, ApprovalRisk.Low), (summary.Suggestion.Decision, summary.Suggestion.Risk));
        Assert.Empty(summary.Suggestion.Reasons);
        Assert.True(summary.PassesInFull);
    }

    [Fact]
    public void RequestInformation_WarnsAboutWhatIsMissing()
    {
        var check = Evaluate(Good with { HasDepartment = false, Deployment = null, ServiceTypeIds = [] }).Checks[0];

        Assert.Equal((Warning, Incomplete, "department,services,vessel"), (check.State, check.Reason, check.Params!["missing"]));
    }

    [Fact]
    public void AnotherOpenRequest_IsAWarning_WithItsNumberAndTheReason()
    {
        var summary = Evaluate(Good with
        {
            OtherOpen = new OpenRequests([new(7, "IMC-REQ-2026-000007", MedicalRequestStage.Approved, null, null, null)], 2),
            DuplicateReason = "The first one will be cancelled.",
        });
        var check = summary.Checks.Single(c => c.Key == ApprovalCheckKeys.Duplicate);

        Assert.Equal((Warning, DuplicateRequest), (check.State, check.Reason));
        Assert.Equal(
            ("IMC-REQ-2026-000007", "2", "The first one will be cancelled."),
            (check.Params!["requests"], check.Params["hidden"], check.Params["reason"]));
        Assert.Equal((SuggestedDecision.Review, ApprovalRisk.Medium), (summary.Suggestion.Decision, summary.Suggestion.Risk));
        Assert.False(summary.PassesInFull);
    }

    [Fact]
    public void AnotherOpenRequest_TheViewerCanNotOpen_IsOnlyCounted()
    {
        var check = Evaluate(Good with { OtherOpen = new OpenRequests([], 1) }).Checks.Single(c => c.Key == ApprovalCheckKeys.Duplicate);

        Assert.Equal((Warning, "1"), (check.State, check.Params!["hidden"]));
        Assert.DoesNotContain("requests", check.Params.Keys);
        Assert.DoesNotContain("reason", check.Params.Keys);
    }

    [Fact]
    public void Clinic_MustBeActive_Accredited_AndOfferTheServices()
    {
        const string key = ApprovalCheckKeys.Clinic;

        Assert.Equal((Warning, NoClinic), Check(Good with { Clinic = null }, key));
        Assert.Equal((Fail, ClinicInactive), Check(Good with { Clinic = Clinic with { IsActive = false } }, key));
        Assert.Equal((Fail, ClinicNotAccredited), Check(Good with { Clinic = Clinic with { IsAccredited = false } }, key));
        Assert.Equal((Fail, ServiceNotOffered), Check(Good with { ServiceTypeIds = [1, 9] }, key));
    }

    [Fact]
    public void Crew_MustBeActive_WithACurrentDeployment()
    {
        const string key = ApprovalCheckKeys.Crew;

        Assert.Equal((Fail, CrewInactive), Check(Good with { CrewActive = false }, key));
        Assert.Equal((Warning, DeploymentEnded), Check(Good with { Deployment = DeploymentStatus.Completed }, key));
        Assert.Equal((Warning, DeploymentEnded), Check(Good with { Deployment = DeploymentStatus.Cancelled }, key));
        Assert.Equal((Pass, CrewActive), Check(Good with { Deployment = DeploymentStatus.Onboard }, key));
    }

    [Theory]
    [InlineData("2026-12-28", Pass, MedicalEnded)]
    [InlineData("2026-12-29", Pass, MedicalEndsSoon)] // its last valid day
    [InlineData("2027-02-27", Pass, MedicalEndsSoon)] // sixty days
    [InlineData("2027-02-28", Pass, MedicalEndsSoon)] // later, but before joining on 1 March
    [InlineData("2027-03-01", Warning, MedicalStillValid)]
    public void MedicalDue_ComparesTheLastClearance_WithTodayAndJoining(string validUntil, ApprovalCheckState state, string reason)
    {
        var date = DateOnly.Parse(validUntil, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal((state, reason), Check(Good with { EarlierClearance = new EarlierClearance(new DateOnly(2025, 12, 1), date) }, ApprovalCheckKeys.MedicalDue));
    }

    [Fact]
    public void MedicalDue_WithoutARecord_IsFineExceptForAPeriodicMedical_AndOtherPurposesHaveNone()
    {
        const string key = ApprovalCheckKeys.MedicalDue;

        Assert.Equal((Pass, NoEarlierMedical), Check(Good, key));
        Assert.Equal((Warning, NoEarlierMedical), Check(Good with { PurposeCode = StandardLookups.PeriodicCode }, key));
        Assert.Equal((ApprovalCheckState.NotApplicable, ApprovalCheckReasons.NotApplicable), Check(Good with { PurposeCode = StandardLookups.VaccinationCode }, key));
        Assert.True(Evaluate(Good with { PurposeCode = StandardLookups.VaccinationCode }).PassesInFull);
    }

    [Fact]
    public void WithoutSeeingOutcomes_MedicalDueIsLeftOut_AndDoesntShowInTheSuggestion()
    {
        var facts = Good with { EarlierClearance = new EarlierClearance(new DateOnly(2026, 11, 1), new DateOnly(2027, 11, 1)) };

        Assert.Equal(SuggestedDecision.Review, Evaluate(facts).Suggestion.Decision);
        var hidden = Evaluate(facts, canSeeOutcome: false);
        Assert.DoesNotContain(hidden.Checks, c => c.Key == ApprovalCheckKeys.MedicalDue);
        Assert.Equal(SuggestedDecision.Approve, hidden.Suggestion.Decision);
    }

    [Fact]
    public void Coverage_IsSetAndFollowsThePolicy()
    {
        const string key = ApprovalCheckKeys.Coverage;

        Assert.Equal("100", Evaluate(Good).Checks.Single(c => c.Key == key).Params!["percent"]);
        Assert.Equal((Warning, CoverageNotSet), Check(Good with { CoverageType = null }, key));
        Assert.Equal((Warning, CoverageDiffers), Check(Good with { CoverageType = CoverageType.PartiallyCovered, CompanySharePercent = 60 }, key));
        Assert.Equal((Pass, CoverageSet), Check(Good with { CoverageType = CoverageType.SelfPay, Policy = null }, key));
    }

    [Fact]
    public void Appointment_IsAhead_Offered_AndHasRoom()
    {
        const string key = ApprovalCheckKeys.Appointment;

        Assert.Equal((Warning, NoAppointment), Check(Good with { AppointmentDate = null }, key));
        Assert.Equal((Fail, AppointmentPassed), Check(Good with { AppointmentDate = new DateOnly(2026, 12, 28) }, key));
        Assert.Equal((Fail, AppointmentPassed), Check(Good with { AppointmentDate = Today, AppointmentStartTime = new TimeOnly(10, 0) }, key)); // now, in Manila
        Assert.Equal((Pass, SlotAvailable), Check(Good with { AppointmentDate = Today, AppointmentStartTime = new TimeOnly(11, 0) }, key));
        Assert.Equal((Warning, SlotNotOffered), Check(Good with { AppointmentStartTime = new TimeOnly(9, 30) }, key));
        Assert.Equal((Pass, SlotAvailable), Check(Good with { OtherBookings = 1 }, key)); // the second of two places is its own
        Assert.Equal((Warning, SlotOverbooked), Check(Good with { OtherBookings = 2 }, key));
    }

    [Fact]
    public void Documents_AreJudgedAsTheApprovalItselfDoes()
    {
        const string key = ApprovalCheckKeys.Documents;

        Assert.Equal((Fail, DocumentsMissing), Check(Good with { Documents = [] }, key));
        Assert.Equal((Fail, DocumentsMissing), Check(Good with { Documents = [Document(1, DocumentVerificationStatus.Rejected)] }, key));
        Assert.Equal((Warning, DocumentsWaiting), Check(Good with { Documents = [Document(1, DocumentVerificationStatus.PendingReview)] }, key));
        Assert.Equal((Pass, DocumentsVerified), Check(Good with { Requirements = [Requirement(1), Requirement(2, RequirementLevel.Optional)] }, key));
    }

    public static TheoryData<ApprovalSummaryFacts, SuggestedDecision, ApprovalRisk, string[]> Suggestions() => new()
    {
        { Good with { Deployment = null }, SuggestedDecision.Review, ApprovalRisk.Medium, ["request-information"] },
        { Good with { Documents = [] }, SuggestedDecision.Review, ApprovalRisk.High, ["documents"] },
        { Good with { AppointmentDate = new DateOnly(2026, 12, 1), CoverageType = null }, SuggestedDecision.Review, ApprovalRisk.High, ["appointment", "coverage"] },
        { Good with { CrewActive = false }, SuggestedDecision.Reject, ApprovalRisk.High, ["crew"] },
        { Good with { Clinic = Clinic with { IsActive = false }, Documents = [] }, SuggestedDecision.Reject, ApprovalRisk.High, ["clinic", "documents"] },
    };

    [Theory]
    [MemberData(nameof(Suggestions))]
    public void TheSuggestion_NamesItsReasons_FailuresFirst(ApprovalSummaryFacts facts, SuggestedDecision decision, ApprovalRisk risk, string[] reasons)
    {
        var summary = Evaluate(facts);

        Assert.Equal((decision, risk), (summary.Suggestion.Decision, summary.Suggestion.Risk));
        Assert.Equal(reasons, summary.Suggestion.Reasons);
        Assert.False(summary.PassesInFull);
    }

    // The service.

    [Fact]
    public async Task TheSummary_IsOnlyForSomeoneWhoCouldDecide()
    {
        async Task<ApprovalSummaryOutcome> Ask(ApprovalSummaryFacts? facts, params string[] granted) =>
            (await new ApprovalSummaryService(new FakeStore(facts), null!, null!, new Calendars(), new Client(), new User(ApproverId), new Granted(granted), new Clock(Now))
                .GetAsync(1, CancellationToken.None)).Outcome;

        Assert.Equal(ApprovalSummaryOutcome.Found, await Ask(Good, Permissions.MedicalRequestsApprove));
        Assert.Equal(ApprovalSummaryOutcome.NotForViewer, await Ask(Good));
        Assert.Equal(ApprovalSummaryOutcome.NotForViewer, await Ask(Good with { Submitter = ApproverId }, Permissions.MedicalRequestsApprove));
        Assert.Equal(ApprovalSummaryOutcome.NotForViewer, await Ask(Good with { Stage = MedicalRequestStage.Approved }, Permissions.MedicalRequestsApprove));
        Assert.Equal(ApprovalSummaryOutcome.NotFound, await Ask(null, Permissions.MedicalRequestsApprove));
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 8)]
    public async Task TheClearance_IsReadOnlyForSomeoneWhoSeesOutcomes(bool canSee, int checks)
    {
        var store = new FakeStore(Good);
        string[] granted = canSee ? [Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClearance] : [Permissions.MedicalRequestsApprove];

        var answer = await new ApprovalSummaryService(store, null!, null!, new Calendars(), new Client(), new User(ApproverId), new Granted(granted), new Clock(Now))
            .GetAsync(1, CancellationToken.None);

        Assert.Equal((canSee, checks), (store.WithClearance, answer.View!.Checks.Count));
    }

    private sealed class FakeStore(ApprovalSummaryFacts? facts) : IApprovalSummaryStore
    {
        public bool WithClearance { get; private set; }

        public Task<ApprovalSummaryFacts?> FactsAsync(int requestId, RequestScopeViewer viewer, bool withClearance, CancellationToken cancellationToken)
        {
            WithClearance = withClearance;
            return Task.FromResult(facts);
        }
    }
}
