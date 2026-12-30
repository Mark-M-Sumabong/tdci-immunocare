using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.Dashboard;

/// <summary>The dashboard's readiness from the medical records (workforce-readiness.md, W-2). Today is 29 December 2026.</summary>
public sealed class DashboardReadinessTests
{
    private static readonly WorkingCalendar Calendar = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);
    private static readonly IReadOnlyList<ResolvedRequirement> Needs = [new(Medical, true, true), new(FitToWork, true, true)];

    private static WorkforceCrewRow Crewed(int id, CrewMedicalStatus? status, int expiry = 300) => new(
        id, $"CRW-{id}", "Test", "Test", "Oiler",
        status is { } known ? new CrewRecordFacts(known, false, false, Today.AddDays(expiry), null, null, null) : null, null, []);

    private static WorkforceData Data(IReadOnlyList<WorkforceCrewRow> crew, params (int Crew, string Purpose)[] requests) => new(
        crew,
        requests.ToLookup(r => r.Crew, r => new WorkforceRequest(r.Crew, MedicalRequestStage.Scheduled, r.Purpose, Today.AddDays(-5))),
        Types, TargetPercent: 90, MarginDays: 0);

    /// <summary>Each with both certificates and an exam on the same day, for a year.</summary>
    private static CrewRecordTimeline Line(IReadOnlyList<int> crew, params (int Crew, DateOnly From)[] records) => new(
        new CrewTimelineData(
            [.. crew.Select(id => new TimelineCrew(id, Needs))],
            [.. records.SelectMany((r, i) => new[] { Medical, FitToWork }.Select(type => new TimelineCertificate(
                (10 * i) + type, r.Crew, type, r.From, r.From.AddYears(1), null, r.From, CertificateState.Current, null, null, null, null)))],
            [.. records.Select((r, i) => new TimelineExam(i + 1, r.Crew, r.From, default, FitnessOutcome.FitToWork))],
            [],
            Types),
        Calendar);

    [Fact]
    public void EveryoneIsReady_InProcess_OrForAction()
    {
        var figures = DashboardReadiness.Build(
            Data(
                [
                    Crewed(1, CrewMedicalStatus.FitToWork), Crewed(2, CrewMedicalStatus.FitWithRestrictions), Crewed(3, CrewMedicalStatus.FitToWork, -1),
                    Crewed(4, CrewMedicalStatus.Unfit), Crewed(5, null), Crewed(6, null),
                ],
                (1, "PEME"), (3, "PEME"), (5, "VACCINATION")),
            Line([1, 2, 3, 4, 5, 6]), Today, 6);

        Assert.Equal([1, 2], figures.ReadyCrew.Order());
        // An open request of a ready crew member doesn't count them twice.
        Assert.Equal((6, 2, 2, 33.3, 90), (figures.TotalCrew, figures.InProcess, figures.ForAction, figures.ReadyPercent, figures.TargetPercent));
    }

    [Fact]
    public void TheTrend_StartsWithTheFirstRecord_AndEndsWithTodaysFigure()
    {
        var figures = DashboardReadiness.Build(
            Data([Crewed(1, CrewMedicalStatus.FitToWork), Crewed(2, CrewMedicalStatus.FitToWork), Crewed(3, null), Crewed(4, null)]),
            Line([1, 2, 3, 4], (1, new DateOnly(2026, 10, 31)), (2, new DateOnly(2026, 12, 1))), Today, 6);

        Assert.Equal([("2026-10", 25.0), ("2026-11", 25.0), ("2026-12", 50.0)], figures.Trend.Select(p => (p.Month, p.ReadyPercent)));
        Assert.All(figures.Trend, p => Assert.Equal(90, p.TargetPercent));
        Assert.Equal((25.0, 25.0, 50.0), (figures.PreviousReadyPercent, figures.PreviousCompliantPercent, figures.CompliantPercent));
    }

    [Fact]
    public void ACertificateThatExpired_LowersOnlyTheMonthsAfterIt()
    {
        var figures = DashboardReadiness.Build(
            Data([Crewed(1, CrewMedicalStatus.FitToWork, -40)]), Line([1], (1, new DateOnly(2025, 11, 10))), Today, 3);

        Assert.Equal([("2026-10", 100.0), ("2026-11", 0.0), ("2026-12", 0.0)], figures.Trend.Select(p => (p.Month, p.ReadyPercent)));
    }

    [Fact]
    public void WithoutRecords_ThereIsNoHistoryToCompareWith()
    {
        var figures = DashboardReadiness.Build(Data([Crewed(1, null)]), Line([1]), Today, 6);

        Assert.Equal("2026-12", Assert.Single(figures.Trend).Month);
        Assert.Null(figures.PreviousReadyPercent);
        Assert.Null(figures.PreviousCompliantPercent);
    }

    [Fact]
    public void WithoutCrew_EverythingIsZero_AndNoCertificateIsNeeded()
    {
        var figures = DashboardReadiness.Build(Data([]), Line([]), Today, 6);

        Assert.Equal((0, 0, 0, 0.0), (figures.TotalCrew, figures.InProcess, figures.ForAction, figures.ReadyPercent));
        Assert.Empty(figures.Certificates);
    }

    [Fact]
    public void OnlyCertificatesSomeoneNeeds_AreShown()
    {
        var figures = DashboardReadiness.Build(Data([Crewed(1, null), Crewed(2, null)]), Line([1, 2], (1, new DateOnly(2026, 12, 1))), Today, 6);

        Assert.Equal([("medical-certificate", "Medical Certificate", 50.0), ("fit-to-work-clearance", "Fit-to-Work Clearance", 50.0)],
            figures.Certificates.Select(c => (c.Key, c.Label, c.Percent)));
    }
}
