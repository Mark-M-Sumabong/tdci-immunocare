using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>The requirements matrix, compliance, readiness and certificate statuses (crew-medical-records.md, decision 3).</summary>
public sealed class CrewComplianceTests
{
    private static readonly IReadOnlyList<ResolvedRequirement> Standard =
        [new(Medical, IsCritical: true, Applies: true), new(FitToWork, IsCritical: true, Applies: true), new(Vaccination, IsCritical: false, Applies: true)];

    private static string Rule(string input, string op, params string[] values) => new ConditionRule([new ConditionClause(input, op, values)], null).ToJson();

    private static CertificateRequirement Row(int type, bool critical, string? condition, bool active = true) =>
        new() { ClientId = Client, CertificateTypeId = type, IsCritical = critical, Condition = condition, IsActive = active };

    private static CrewRecordFacts Facts(
        int? medical = 300, int? clearance = 300, int? vaccination = 300, FitnessOutcome? outcome = FitnessOutcome.FitToWork)
    {
        var certificates = new List<CrewCertificate>();
        void Add(int type, int? days)
        {
            if (days is { } count)
            {
                certificates.Add(Certificate(type, Today.AddYears(-1), Today.AddDays(count)));
            }
        }

        Add(Medical, medical);
        Add(FitToWork, clearance);
        Add(Vaccination, vaccination);
        return CrewCompliance.Facts(outcome is null ? null : Active(outcome), certificates, Standard, FitToWork);
    }

    // ---- The matrix ----

    [Theory]
    [InlineData("PA", true)]
    [InlineData("pa", true)]
    [InlineData("LR", null)]
    [InlineData(null, false)]
    public void TheStandardMatrix_NeedsTheTwoClearancesOfEveryone_AndVaccinationByFlag(string? flag, bool? vaccinationApplies)
    {
        var resolved = CertificateRequirements.Resolve(Matrix, new CrewRequirementInputs("Oiler", CrewAssignments.Onboard, flag));

        Assert.Equal([new(Medical, true, true), new(FitToWork, true, true)], resolved.Where(r => r.CertificateTypeId != Vaccination));
        Assert.Equal(vaccinationApplies, resolved.SingleOrDefault(r => r.CertificateTypeId == Vaccination)?.Applies);
    }

    [Theory]
    [InlineData("rank", "Chief Cook", "chief cook", true)]
    [InlineData("rank", "Oiler", "Chief Cook", null)]
    [InlineData("rank", null, "Chief Cook", false)]
    [InlineData("crewAssignment", "onboard", "onboard", true)]
    [InlineData("crewAssignment", "none", "onboard", null)]
    [InlineData("vesselType", "tanker", "tanker", true)]
    [InlineData("vesselType", null, "tanker", false)]
    [InlineData("flagState", "LR", "PA", null)]
    public void EachInput_Decides_AndAnUnknownOneNeverCounts(string input, string? value, string needed, bool? applies)
    {
        var inputs = new CrewRequirementInputs(
            input == "rank" ? value : null, input == "crewAssignment" ? value : null, input == "flagState" ? value : null, input == "vesselType" ? value : null);

        var resolved = CertificateRequirements.Resolve([Row(DrugTest, critical: true, Rule(input, "in", needed))], inputs);

        Assert.Equal(applies, resolved.SingleOrDefault()?.Applies);
        var facts = CrewCompliance.Facts(Active(), [], resolved, FitToWork);
        Assert.Equal(applies == true ? RecordCompliance.NonCompliant : RecordCompliance.Compliant, CrewCompliance.ComplianceOf(facts, Today));
    }

    [Fact]
    public void ATypeWithSeveralRules_AppliesWhenAnyDoes_AndIsCriticalWhenAnApplyingOneIs()
    {
        var flag = Rule("flagState", "in", "PA");
        var inputs = new CrewRequirementInputs("Oiler", "onboard", null);

        Assert.Equal([new(DrugTest, false, true)], CertificateRequirements.Resolve([Row(DrugTest, true, flag), Row(DrugTest, false, null)], inputs));
        Assert.Equal([new(DrugTest, true, true)],
            CertificateRequirements.Resolve([Row(DrugTest, true, flag), Row(DrugTest, false, null)], inputs with { FlagState = "PA" }));
        Assert.Empty(CertificateRequirements.Resolve([Row(DrugTest, true, null, active: false)], inputs));
        // A rule that can't be read never makes anyone non-compliant.
        Assert.Equal([new(DrugTest, true, false)], CertificateRequirements.Resolve([Row(DrugTest, true, "not json")], inputs));
    }

    [Theory]
    [InlineData(DeploymentStatus.Onboard, "onboard")]
    [InlineData(DeploymentStatus.Planned, "joining")]
    [InlineData(DeploymentStatus.Completed, "none")]
    [InlineData(null, "none")]
    public void TheAssignment_SaysOnlyWhatTheDataKnows(DeploymentStatus? status, string expected) => Assert.Equal(expected, CrewAssignments.Of(status));

    // ---- Statuses and compliance ----

    [Theory]
    [InlineData(-1, CertificateStatus.Expired)]
    [InlineData(0, CertificateStatus.Expiring)]
    [InlineData(30, CertificateStatus.Expiring)]
    [InlineData(31, CertificateStatus.Valid)]
    public void ACertificate_IsValidOnItsLastDay_AndExpiringUpToExactlyThirtyDays(int days, CertificateStatus expected) =>
        Assert.Equal(expected, CrewCompliance.StatusOf(Today.AddDays(days), Today));

    [Fact]
    public void WithoutAnExpiry_ItStaysValid() => Assert.Equal(CertificateStatus.Valid, CrewCompliance.StatusOf(null, Today));

    [Theory]
    [InlineData(300, 300, 300, RecordCompliance.Compliant)]
    [InlineData(31, 31, 31, RecordCompliance.Compliant)]
    [InlineData(30, 300, 300, RecordCompliance.ActionRequired)]
    [InlineData(0, 300, 300, RecordCompliance.ActionRequired)]
    [InlineData(-1, 300, 300, RecordCompliance.NonCompliant)]
    [InlineData(300, null, 300, RecordCompliance.NonCompliant)]
    [InlineData(300, 300, 30, RecordCompliance.ActionRequired)]
    [InlineData(300, 300, -1, RecordCompliance.ActionRequired)]
    [InlineData(300, 300, null, RecordCompliance.ActionRequired)]
    [InlineData(-1, 300, null, RecordCompliance.NonCompliant)]
    public void Compliance_AtEveryBoundary(int? medical, int? clearance, int? vaccination, RecordCompliance expected) =>
        Assert.Equal(expected, CrewCompliance.ComplianceOf(Facts(medical, clearance, vaccination), Today));

    [Fact]
    public void ComplianceMovesWithTheDate_WithoutAnyChangeToTheFacts()
    {
        var facts = Facts(medical: 40, clearance: 40);

        Assert.Equal(
            [RecordCompliance.Compliant, RecordCompliance.ActionRequired, RecordCompliance.ActionRequired, RecordCompliance.NonCompliant],
            new[] { 9, 10, 40, 41 }.Select(day => CrewCompliance.ComplianceOf(facts, Today.AddDays(day))));
    }

    [Fact]
    public void ANotAcceptableCertificate_CountsAsMissing()
    {
        var facts = CrewCompliance.Facts(
            Active(), [Certificate(DrugTest, outcome: CertificateOutcome.NotAcceptable)], [new ResolvedRequirement(DrugTest, true, true)], FitToWork);

        Assert.True(facts.CriticalMissing);
        Assert.Equal(RecordCompliance.NonCompliant, CrewCompliance.ComplianceOf(facts, Today));
    }

    [Fact]
    public void TheFacts_KeepTheEarliestExpiry_AndTheBestOfSeveral()
    {
        var facts = CrewCompliance.Facts(
            Active(),
            [
                Certificate(Medical, expires: Today.AddDays(90)),
                Certificate(FitToWork, expires: Today.AddDays(60)),
                Certificate(Other, expires: Today.AddDays(5)),
                Certificate(Other, expires: Today.AddDays(200)),
            ],
            [.. Standard, new ResolvedRequirement(Other, false, true)],
            FitToWork);

        Assert.Equal(
            new CrewRecordFacts(CrewMedicalStatus.FitToWork, false, true, Today.AddDays(60), Today.AddDays(200), Today.AddDays(5), Today.AddDays(60)),
            facts);
    }

    // ---- Medical status and readiness ----

    [Theory]
    [InlineData(null, 300, ClearanceReadiness.NotReady)]
    [InlineData(FitnessOutcome.Unfit, 300, ClearanceReadiness.NotReady)]
    [InlineData(FitnessOutcome.Unfit, -1, ClearanceReadiness.NotReady)]
    [InlineData(FitnessOutcome.Pending, 300, ClearanceReadiness.NotReady)]
    [InlineData(FitnessOutcome.FitToWork, -1, ClearanceReadiness.Expired)]
    [InlineData(FitnessOutcome.FitToWork, null, ClearanceReadiness.NotReady)]
    [InlineData(FitnessOutcome.FitToWork, 0, ClearanceReadiness.ReadyForOnboarding)]
    [InlineData(FitnessOutcome.FitWithRestrictions, 300, ClearanceReadiness.ReadyWithRestrictions)]
    [InlineData(FitnessOutcome.FitWithRestrictions, -1, ClearanceReadiness.Expired)]
    public void Readiness_FollowsTheOrderOfTheRules(FitnessOutcome? outcome, int? clearance, ClearanceReadiness expected) =>
        Assert.Equal(expected, CrewCompliance.ReadinessOf(Facts(clearance: clearance, outcome: outcome), Today));

    [Fact]
    public void AnExpiredCritical_ReadsExpired_EvenWhenAnotherIsMissing() =>
        Assert.Equal(ClearanceReadiness.Expired, CrewCompliance.ReadinessOf(Facts(medical: null, clearance: -1), Today));

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(null, false)]
    public void ValidClearance_IncludesTheLastDay(int? days, bool expected) =>
        Assert.Equal(expected, CrewCompliance.HasValidClearance(Facts(clearance: days), Today));

    [Theory]
    [InlineData(FitnessOutcome.FitWithRestrictions, FitnessOutcome.FitToWork)]
    [InlineData(FitnessOutcome.Pending, FitnessOutcome.FitWithRestrictions)]
    [InlineData(FitnessOutcome.Unfit, FitnessOutcome.Pending)]
    [InlineData(FitnessOutcome.Unfit, FitnessOutcome.FitToWork)]
    public void OnTheSameDay_TheStricterOutcomeDecides_WhicheverWasFinalizedLast(FitnessOutcome stricter, FitnessOutcome milder)
    {
        var strict = Active(stricter, Today.AddDays(-2));
        var mild = Active(milder, Today.AddDays(-2));
        var strictAfter = Active(stricter, Today.AddDays(-2));

        Assert.Same(strict, CrewCompliance.CurrentExam([strict, mild]));
        Assert.Same(strictAfter, CrewCompliance.CurrentExam([mild, strictAfter]));
        // A later exam still decides, and so does the milder one once the stricter is corrected.
        var next = Active(milder, Today.AddDays(-1));
        Assert.Same(next, CrewCompliance.CurrentExam([strict, mild, next]));
        Assert.Same(mild, CrewCompliance.CurrentExam([mild]));

        // The same answer for any day in the reports and the dashboard.
        var timeline = new CrewRecordTimeline(
            new CrewTimelineData(
                [new TimelineCrew(1, [])], [],
                [
                    new TimelineExam(1, 1, Today, At(Today), stricter),
                    new TimelineExam(2, 1, Today, At(Today).AddHours(5), milder),
                ],
                [], []),
            null!);
        Assert.Equal(1, timeline.Of(new TimelineCrew(1, []), Today).Exam?.Id);
    }

    [Fact]
    public void TheCurrentExam_IsTheLatestActiveOneByExamDate_NotTheLastEntered()
    {
        var latest = Active(FitnessOutcome.Unfit, Today.AddDays(-5));
        var enteredLater = Active(FitnessOutcome.FitToWork, Today.AddDays(-90));
        var filing = Active(null, kind: RecordEntryKind.CertificateFiling);

        Assert.Same(latest, CrewCompliance.CurrentExam([latest, enteredLater, filing, Draft(exam: Today)]));
        Assert.Null(CrewCompliance.CurrentExam([filing]));
        Assert.Equal(CrewMedicalStatus.NoRecord, CrewCompliance.Facts(null, [], Standard, FitToWork).MedicalStatus);
    }

    [Fact]
    public void Lines_ShowWhatIsHeld_AndWhatIsMissing()
    {
        IReadOnlyList<ResolvedRequirement> requirements = [.. Standard.Take(2), new ResolvedRequirement(Vaccination, false, Applies: false)];
        var medical = Certificate(Medical, expires: Today.AddDays(10));
        var withdrawn = Certificate(FitToWork, expires: Today.AddDays(100));
        withdrawn.Withdraw(WithdrawalReasons.EnteredInError, 7, At(Today));

        var lines = CrewCompliance.Lines([medical, withdrawn, Certificate(Other)], requirements, Today);

        Assert.Equal(
            [
                (Medical, CertificateStatus.Expiring, true, false),
                (FitToWork, CertificateStatus.Missing, true, false),
                (Vaccination, CertificateStatus.Missing, false, true),
                (Other, CertificateStatus.Valid, false, false),
            ],
            lines.Select(l => (l.CertificateTypeId, l.Status, l.Required, l.ToBeConfirmed)));
        Assert.True(CrewCompliance.IsExpiringSoon(lines));
        Assert.False(CrewCompliance.IsExpiringSoon(CrewCompliance.Lines([Certificate(Other, expires: Today)], requirements, Today)));
    }
}
