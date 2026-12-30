using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.PemeCertificates;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.PemeCertificates;

/// <summary>What each open PEME waits for, and who can tell (peme-certificates.md, section 3.2).</summary>
public sealed class PemeRulesTests
{
    /// <summary>10:00 on 29 December in Manila.</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 2, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Today = new(2026, 12, 29);
    private static readonly WorkingCalendar Manila = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);

    private static PemeFacts Facts(MedicalRequestStage stage) => new(stage, Now.AddDays(-9), Today.AddDays(5));

    private static PemeWaiting? Wait(PemeFacts facts, bool canSeeOutcome = true) => PemeRules.WaitingFor(facts, canSeeOutcome, Manila, Now);

    private static PemeWaiting Expect(PemeWait wait, int daysAgo) => new(wait, Today.AddDays(-daysAgo));

    [Fact]
    public void AnOpenQuestion_ComesBeforeTheApproval_WhichWaitsAgainFromTheAnswer()
    {
        var pending = Facts(MedicalRequestStage.PendingApproval);

        Assert.Equal(Expect(PemeWait.Approval, 9), Wait(pending));
        Assert.Equal(Expect(PemeWait.Answer, 4), Wait(pending with { QuestionSentAt = Now.AddDays(-4) }));
        Assert.Equal(Expect(PemeWait.Approval, 2), Wait(pending with { AnsweredAt = Now.AddDays(-2) }));
        Assert.Equal(Expect(PemeWait.Answer, 1), Wait(pending with { AnsweredAt = Now.AddDays(-2), QuestionSentAt = Now.AddDays(-1) }));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Approved, PemeWait.Confirmation)]
    [InlineData(MedicalRequestStage.Scheduled, PemeWait.Appointment)]
    public void AnAppointment_IsMissed_WhenItsDayHasEnded(MedicalRequestStage stage, PemeWait expected)
    {
        Assert.Equal(Expect(expected, 9), Wait(Facts(stage)));
        Assert.Equal(Expect(expected, 9), Wait(Facts(stage) with { AppointmentDate = Today }));
        Assert.Equal(Expect(PemeWait.Missed, 1), Wait(Facts(stage) with { AppointmentDate = Today.AddDays(-1) }));
    }

    [Fact]
    public void TheClinicsClock_DecidesWhetherItWasMissed()
    {
        // 18:00 on the 28th in Los Angeles: that day isn't over there.
        var yesterday = Facts(MedicalRequestStage.Scheduled) with { AppointmentDate = Today.AddDays(-1) };

        Assert.Equal(PemeWait.Appointment, Wait(yesterday with { AppointmentTimeZoneId = "America/Los_Angeles" })!.For);
        Assert.Equal(PemeWait.Missed, Wait(yesterday with { AppointmentTimeZoneId = "Asia/Manila" })!.For);
    }

    [Fact]
    public void AtTheClinic_UntilEveryTestIsFinished()
    {
        var checkedIn = Facts(MedicalRequestStage.InProgress) with { CheckedIn = true, Tests = 7, TestsFinished = 6, LastTestFinishedAt = Now.AddDays(-3) };

        Assert.Equal(Expect(PemeWait.Examination, 9), Wait(checkedIn));
        Assert.Equal(Expect(PemeWait.Results, 3), Wait(checkedIn with { TestsFinished = 7 }));
        Assert.Equal(Expect(PemeWait.Results, 9), Wait(Facts(MedicalRequestStage.InProgress) with { CheckedIn = true })); // No tests to wait for.
        Assert.Equal(Expect(PemeWait.Examination, 9), Wait(Facts(MedicalRequestStage.InProgress))); // An older one says nothing about its tests.
    }

    [Theory]
    [InlineData(MedicalClearance.Pending, PemeWait.Evaluation)]
    [InlineData(MedicalClearance.Cleared, PemeWait.Release)]
    [InlineData(MedicalClearance.ConditionallyCleared, PemeWait.Release)]
    [InlineData(MedicalClearance.NotCleared, PemeWait.Release)]
    public void TheClearance_IsToldOnlyToThoseWhoMaySeeIt(MedicalClearance clearance, PemeWait expected)
    {
        var recorded = Facts(MedicalRequestStage.ForReview) with { ResultsRecordedAt = Now.AddDays(-2), Clearance = clearance };

        Assert.Equal(Expect(expected, 2), Wait(recorded));
        Assert.Equal(Expect(PemeWait.UnderReview, 2), Wait(recorded, canSeeOutcome: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOlderRequest_InResultsAndClearance_StillWaitsForThem(bool canSeeOutcome) =>
        Assert.Equal(Expect(PemeWait.Results, 9), Wait(Facts(MedicalRequestStage.ForReview), canSeeOutcome));

    [Fact]
    public void EveryOpenPeme_WaitsForOneVisibleThing_AndAClosedOneForNothing()
    {
        foreach (var stage in Enum.GetValues<MedicalRequestStage>())
        {
            foreach (var canSeeOutcome in new[] { true, false })
            {
                var waiting = Wait(Facts(stage) with { ResultsRecordedAt = Now, Clearance = MedicalClearance.Pending }, canSeeOutcome);

                Assert.Equal(WorkforceRequest.OpenStages.Contains(stage), waiting is not null);
                Assert.True(waiting is null || PemeRules.Visible(canSeeOutcome).Contains(waiting.For), $"{stage}");
            }
        }
    }

    [Fact]
    public void TheFilters_NeverTellTheTwoReviewStepsApart()
    {
        Assert.Equal([PemeWait.UnderReview], PemeRules.Visible(false).Except(PemeRules.Visible(true)));
        Assert.Equal([PemeWait.Evaluation, PemeWait.Release], PemeRules.Visible(true).Except(PemeRules.Visible(false)));
    }

    [Fact]
    public void TheDays_AreTheCompanys()
    {
        // 23:30 UTC on the 20th is the 21st in Manila.
        var facts = Facts(MedicalRequestStage.PendingApproval) with { StageSince = new DateTimeOffset(2026, 12, 20, 23, 30, 0, TimeSpan.Zero) };

        Assert.Equal(new DateOnly(2026, 12, 21), Wait(facts)!.Since);
    }

    // ---- Won't finish in time ----

    [Theory]
    [InlineData(5, 10, false)]
    [InlineData(10, 10, false)]
    [InlineData(11, 10, true)]
    [InlineData(-1, 10, true)]
    [InlineData(0, null, false)]
    [InlineData(300, null, false)]
    [InlineData(-1, null, true)]
    [InlineData(5, -3, false)] // An overdue joining is no date to be late for.
    [InlineData(-1, -3, true)]
    public void ItIsLate_ForTheNextJoining_OrPastItsTarget(int target, int? joining, bool expected) =>
        Assert.Equal(expected, PemeRules.IsLate(
            MedicalRequestStage.Scheduled, Today.AddDays(target), joining is { } days ? PlannedJoining.Of(Today.AddDays(days), 0) : null, Today));

    [Fact]
    public void AClosedOne_IsNeverLate() => Assert.False(PemeRules.IsLate(MedicalRequestStage.Completed, Today.AddDays(-30), null, Today));

    [Fact]
    public void EveryCode_IsDifferent()
    {
        string[] codes =
        [
            .. Enum.GetValues<PemeWait>().Select(PemeCertificateCodes.Of), .. Enum.GetValues<CertificateRenewal>().Select(PemeCertificateCodes.Of),
        ];

        Assert.Equal(codes.Length, codes.Distinct().Count());
    }
}
