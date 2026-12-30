using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.Workforce;

/// <summary>Readiness on the joining date, blockers, progress and Needs attention (workforce-readiness.md, section 3).</summary>
public sealed class WorkforceRulesTests
{
    private static readonly IReadOnlyList<ResolvedRequirement> Requirements =
        [new(Medical, IsCritical: true, Applies: true), new(FitToWork, IsCritical: true, Applies: true), new(Vaccination, IsCritical: false, Applies: true)];

    /// <summary>One crew member's record. Days are from today; null is no certificate.</summary>
    private sealed record Person(CrewRecordFacts Facts, IReadOnlyList<CertificateLine> Lines)
    {
        public static Person With(
            int? medical = 300, int? clearance = 300, int? vaccination = 300, FitnessOutcome? outcome = FitnessOutcome.FitToWork, params CrewCertificate[] more)
        {
            List<CrewCertificate> held = [.. more];
            foreach (var (type, days) in new[] { (Medical, medical), (FitToWork, clearance), (Vaccination, vaccination) })
            {
                if (days is { } count)
                {
                    held.Add(Certificate(type, Today.AddYears(-1), Today.AddDays(count)));
                }
            }

            return new Person(
                CrewCompliance.Facts(outcome is null ? null : Active(outcome), held, Requirements, FitToWork),
                CrewCompliance.Lines(held, Requirements, Today));
        }

        public IReadOnlyList<WorkforceBlocker> Blockers(PlannedJoining? joining = null) => WorkforceRules.Blockers(Facts.MedicalStatus, Lines, joining, Today);
    }

    private static PlannedJoining Joining(int days, int margin = 0) => PlannedJoining.Of(Today.AddDays(days), margin);

    private static WorkforceRequest Request(string purpose, int target, MedicalRequestStage stage = MedicalRequestStage.Scheduled, int id = 1) =>
        new(id, stage, purpose, Today.AddDays(target));

    // ---- The joining date ----

    [Theory]
    [InlineData(19, JoiningReadiness.ExpiresBeforeJoining)] // Ends the day before.
    [InlineData(20, JoiningReadiness.ReadyToJoin)] // The last valid day is the joining day.
    [InlineData(21, JoiningReadiness.ReadyToJoin)]
    [InlineData(-1, JoiningReadiness.NotReady)]
    [InlineData(null, JoiningReadiness.NotReady)]
    public void ACriticalCertificate_MustLastUntilTheJoiningDay(int? medical, JoiningReadiness expected) =>
        Assert.Equal(expected, WorkforceRules.JoiningOf(Person.With(medical).Facts, Joining(20), Today));

    [Theory]
    [InlineData(29, JoiningReadiness.ExpiresBeforeJoining)]
    [InlineData(30, JoiningReadiness.ReadyToJoin)]
    public void TheMargin_AsksForMoreDaysAfterJoining(int medical, JoiningReadiness expected) =>
        Assert.Equal(expected, WorkforceRules.JoiningOf(Person.With(medical).Facts, Joining(20, margin: 10), Today));

    [Theory]
    [InlineData(FitnessOutcome.FitWithRestrictions, JoiningReadiness.ReadyWithRestrictions)]
    [InlineData(FitnessOutcome.Unfit, JoiningReadiness.NotReady)]
    [InlineData(FitnessOutcome.Pending, JoiningReadiness.NotReady)]
    [InlineData(null, JoiningReadiness.NotReady)]
    public void TheLatestExam_Decides(FitnessOutcome? outcome, JoiningReadiness expected) =>
        Assert.Equal(expected, WorkforceRules.JoiningOf(Person.With(outcome: outcome).Facts, Joining(20), Today));

    [Fact]
    public void Overdue_ComesFirst_AndTheJoiningDayItselfIsNot()
    {
        Assert.Equal(JoiningReadiness.Overdue, WorkforceRules.JoiningOf(Person.With().Facts, Joining(-1), Today));
        Assert.Equal(JoiningReadiness.Overdue, WorkforceRules.JoiningOf(Person.With(medical: null).Facts, Joining(-1, margin: 30), Today));
        Assert.Equal(JoiningReadiness.ReadyToJoin, WorkforceRules.JoiningOf(Person.With().Facts, Joining(0), Today));
    }

    [Fact]
    public void ANonCriticalCertificate_NeverBlocks()
    {
        var person = Person.With(vaccination: null);

        Assert.Equal(JoiningReadiness.ReadyToJoin, WorkforceRules.JoiningOf(person.Facts, Joining(20), Today));
        Assert.Empty(person.Blockers(Joining(20)));
        Assert.Empty(Person.With(vaccination: -5).Blockers(Joining(20)));
    }

    // ---- Blockers ----

    [Fact]
    public void Blockers_AreInOrder_WithTheirDatesAndWhoActs()
    {
        Assert.Equal(
            [
                new WorkforceBlocker(WorkforceBlockerKind.NotCleared),
                new WorkforceBlocker(WorkforceBlockerKind.CertificateExpired, FitToWork, Today.AddDays(-3)),
                new WorkforceBlocker(WorkforceBlockerKind.CertificateMissing, Medical),
            ],
            Person.With(medical: null, clearance: -3, outcome: FitnessOutcome.Pending).Blockers(Joining(20)));
        Assert.Equal(
            [new WorkforceBlocker(WorkforceBlockerKind.ExpiresBeforeJoining, Medical, Today.AddDays(5))],
            Person.With(medical: 5).Blockers(Joining(20)));

        Assert.Equal(
            [WorkforceActor.Medical, WorkforceActor.Crewing, WorkforceActor.Crewing, WorkforceActor.Medical, WorkforceActor.Crewing],
            Enum.GetValues<WorkforceBlockerKind>().Select(k => new WorkforceBlocker(k).Actor));
    }

    [Fact]
    public void UnfitAndPending_GiveTheSameBlockers()
    {
        var unfit = Person.With(outcome: FitnessOutcome.Unfit).Blockers(Joining(20));

        Assert.Equal([new WorkforceBlocker(WorkforceBlockerKind.NotCleared)], unfit);
        Assert.Equal(unfit, Person.With(outcome: FitnessOutcome.Pending).Blockers(Joining(20)));
    }

    [Fact]
    public void ACertificateWithAProblem_ReadsAsMissing()
    {
        var problem = Certificate(Medical, Today, Today.AddYears(1), outcome: CertificateOutcome.NotAcceptable);

        Assert.Equal([new WorkforceBlocker(WorkforceBlockerKind.CertificateMissing, Medical)], Person.With(medical: null, more: problem).Blockers());
    }

    [Fact]
    public void AnEarlyExpiry_BlocksOnlyWithADateToJoin()
    {
        Assert.Empty(Person.With(medical: 5).Blockers());
        Assert.Empty(Person.With(medical: 5).Blockers(Joining(-1, margin: 30)));
    }

    /// <summary>The filters count with the profile, the panel lists from the certificates: they must never disagree.</summary>
    [Fact]
    public void TheProfileAndTheCertificates_AlwaysAgree()
    {
        int?[] expiries = [null, -1, 0, 10, 20, 25, 300];
        FitnessOutcome?[] outcomes = [null, .. Enum.GetValues<FitnessOutcome>()];
        PlannedJoining?[] joinings = [null, Joining(-1), Joining(0), Joining(20), Joining(20, margin: 10)];
        foreach (var medical in expiries)
        {
            foreach (var clearance in expiries)
            {
                foreach (var outcome in outcomes)
                {
                    var person = Person.With(medical, clearance, outcome: outcome);
                    foreach (var joining in joinings)
                    {
                        var blockers = person.Blockers(joining);
                        Assert.Equal(blockers.Count == 0 ? null : blockers[0].Kind, WorkforceRules.MainBlocker(person.Facts, joining, Today));

                        var ready = joining is null || joining.IsOverdue(Today)
                            ? WorkforceRules.IsReady(CrewCompliance.ReadinessOf(person.Facts, Today))
                            : WorkforceRules.IsReady(WorkforceRules.JoiningOf(person.Facts, joining, Today));
                        Assert.Equal(ready, blockers.Count == 0);
                    }
                }
            }
        }
    }

    // ---- The tiles' rules ----

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public void JoiningSoon_IsTodayToDay30(int days, bool expected) => Assert.Equal(expected, WorkforceRules.IsJoiningSoon(Joining(days), Today));

    [Theory]
    [InlineData(-1, false)] // Expired: not ready any more.
    [InlineData(0, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public void ExpiringSoon_CountsOnlyPeopleReadyNow(int medical, bool expected)
    {
        Assert.Equal(expected, WorkforceRules.IsExpiringSoon(Person.With(medical).Facts, Today));
        Assert.False(WorkforceRules.IsExpiringSoon(Person.With(medical, outcome: FitnessOutcome.Unfit).Facts, Today));
    }

    [Theory]
    [InlineData(JoiningReadiness.NotReady, 10, WorkforceProgress.None, true)]
    [InlineData(JoiningReadiness.NotReady, 10, WorkforceProgress.Late, true)]
    [InlineData(JoiningReadiness.NotReady, 10, WorkforceProgress.InTime, false)]
    [InlineData(JoiningReadiness.ExpiresBeforeJoining, 10, WorkforceProgress.None, true)]
    [InlineData(JoiningReadiness.ReadyToJoin, 10, WorkforceProgress.None, false)]
    [InlineData(JoiningReadiness.ReadyWithRestrictions, 10, WorkforceProgress.None, false)]
    [InlineData(JoiningReadiness.NotReady, 31, WorkforceProgress.None, false)]
    [InlineData(JoiningReadiness.Overdue, -1, WorkforceProgress.None, false)]
    public void NeedsAttention_IsSoon_NotReady_AndNotFixedInTime(JoiningReadiness readiness, int days, WorkforceProgress progress, bool expected) =>
        Assert.Equal(expected, WorkforceRules.NeedsAttention(readiness, Joining(days), progress, Today));

    [Fact]
    public void SomeoneWithoutAJoining_NeverNeedsAttention() =>
        Assert.False(WorkforceRules.NeedsAttention(null, null, WorkforceProgress.None, Today));

    // ---- Progress ----

    [Theory]
    [InlineData("PEME", WorkforceProgress.InTime)]
    [InlineData("PERIODIC", WorkforceProgress.InTime)]
    [InlineData("FIT-TO-WORK", WorkforceProgress.None)] // Gives no Medical Certificate.
    [InlineData("VACCINATION", WorkforceProgress.None)]
    [InlineData("DIAGNOSTIC", WorkforceProgress.None)]
    [InlineData("OTHER", WorkforceProgress.None)]
    public void ARequest_MustGiveEverythingThatIsMissing(string purpose, WorkforceProgress expected)
    {
        var blockers = Person.With(medical: null, clearance: null).Blockers(Joining(20));

        Assert.Equal(expected, Progress(blockers, Joining(20), Request(purpose, 10)).Progress);
    }

    [Fact]
    public void AVaccination_IsntShownAsHelping_ButAFitToWorkRequestIs()
    {
        var blockers = Person.With(medical: null, clearance: null).Blockers(Joining(20));

        Assert.Empty(Progress(blockers, Joining(20), Request("VACCINATION", 10)).Requests);
        Assert.Single(Progress(blockers, Joining(20), Request("FIT-TO-WORK", 10)).Requests);
    }

    [Theory]
    [InlineData(FitnessOutcome.Unfit)]
    [InlineData(null)]
    public void SomeoneNotCleared_NeedsAnExamThatClears(FitnessOutcome? outcome)
    {
        var blockers = Person.With(outcome: outcome).Blockers(Joining(20));

        Assert.Equal(WorkforceProgress.InTime, Progress(blockers, Joining(20), Request("FIT-TO-WORK", 10)).Progress);
        Assert.Equal(WorkforceProgress.None, Progress(blockers, Joining(20), Request("DIAGNOSTIC", 10)).Progress);
    }

    [Theory]
    [InlineData(-1, WorkforceProgress.Late)]
    [InlineData(0, WorkforceProgress.InTime)]
    [InlineData(20, WorkforceProgress.InTime)]
    [InlineData(21, WorkforceProgress.Late)]
    public void ATargetAfterTheJoiningDay_OrAlreadyPassed_IsLate(int target, WorkforceProgress expected)
    {
        var blockers = Person.With(medical: null).Blockers(Joining(20));

        Assert.Equal(expected, Progress(blockers, Joining(20), Request("PEME", target)).Progress);
        Assert.Equal(WorkforceProgress.InTime, Progress(Person.With(medical: null).Blockers(), null, Request("PEME", target)).Progress);
        Assert.Equal(WorkforceProgress.InTime, Progress(blockers, Joining(-5), Request("PEME", target)).Progress);
    }

    [Fact]
    public void ANewRequest_MakesUpForOneThatMissedItsTarget()
    {
        var blockers = Person.With(medical: null).Blockers(Joining(20));

        Assert.Equal(WorkforceProgress.InTime, Progress(blockers, Joining(20), Request("PEME", -3, id: 1), Request("PEME", 10, id: 2)).Progress);
    }

    [Fact]
    public void TheEarliestRequest_ComesFirst_AndOneInTimeIsEnough()
    {
        var blockers = Person.With(medical: null).Blockers(Joining(20));

        var result = Progress(blockers, Joining(20), Request("PEME", 40, id: 1), Request("PERIODIC", 10, id: 2));

        Assert.Equal(WorkforceProgress.InTime, result.Progress);
        Assert.Equal([2, 1], result.Requests.Select(r => r.Id));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Draft, false)]
    [InlineData(MedicalRequestStage.PendingApproval, true)]
    [InlineData(MedicalRequestStage.Approved, true)]
    [InlineData(MedicalRequestStage.Rejected, false)]
    [InlineData(MedicalRequestStage.Scheduled, true)]
    [InlineData(MedicalRequestStage.InProgress, true)]
    [InlineData(MedicalRequestStage.ForReview, true)]
    [InlineData(MedicalRequestStage.Completed, false)]
    [InlineData(MedicalRequestStage.Cancelled, false)]
    public void OnlyOpenRequests_Count(MedicalRequestStage stage, bool open)
    {
        var blockers = Person.With(medical: null).Blockers();

        Assert.Equal(open ? WorkforceProgress.InTime : WorkforceProgress.None, Progress(blockers, null, Request("PEME", 10, stage)).Progress);
    }

    [Fact]
    public void WithNothingBlocking_NothingIsInProgress() =>
        Assert.Same(WorkforceProgressResult.Nothing, Progress(Person.With().Blockers(), null, Request("PEME", 10)));

    private static WorkforceProgressResult Progress(IReadOnlyCollection<WorkforceBlocker> blockers, PlannedJoining? joining, params WorkforceRequest[] requests) =>
        WorkforceProgressRules.Of(blockers, requests, Types, joining, Today);
}
