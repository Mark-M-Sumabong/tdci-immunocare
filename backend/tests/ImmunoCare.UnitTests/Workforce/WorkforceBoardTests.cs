using System.Text;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.Workforce;

/// <summary>The list's filters and orders, the tiles, the weeks and the file (workforce-readiness.md, section 5).</summary>
public sealed class WorkforceBoardTests
{
    private static readonly NamedReference Aurora = new(1, "MV Aurora");
    private static readonly NamedReference Borealis = new(2, "MV Borealis");

    private static CrewRecordFacts Facts(CrewMedicalStatus status, int? expiry = 300) =>
        new(status, expiry is null, false, expiry is { } days ? Today.AddDays(days) : null, null, null, null);

    private static PlannedDeployment Plan(int days, NamedReference? vessel = null, int id = 1) => new(id, vessel ?? Aurora, "Cook", Today.AddDays(days));

    private static WorkforcePerson Person(int id, string name, CrewRecordFacts? facts, NamedReference? onboard = null, params PlannedDeployment[] planned) =>
        WorkforcePerson.Of(new WorkforceCrewRow(id, $"CRW-{id}", name, "Test", "Oiler", facts, onboard, planned), 0, Today);

    private static IReadOnlyList<WorkforcePerson> Company()
    {
        var helped = Person(5, "Echo", null, null, Plan(9, Borealis));
        helped.SetProgress(new WorkforceProgressResult(WorkforceProgress.InTime, [new WorkforceRequest(1, MedicalRequestStage.Scheduled, "PEME", Today.AddDays(5))]));
        return
        [
            Person(1, "Alpha", Facts(CrewMedicalStatus.FitToWork), null, Plan(20)),
            Person(2, "Bravo", Facts(CrewMedicalStatus.FitToWork, 10), null, Plan(20)),
            Person(3, "Charlie", Facts(CrewMedicalStatus.Unfit), null, Plan(3, Borealis)),
            Person(4, "Delta", Facts(CrewMedicalStatus.FitWithRestrictions), Aurora, Plan(40, Borealis)),
            helped,
            Person(6, "Foxtrot", Facts(CrewMedicalStatus.FitToWork, -1), null, Plan(-4)),
            Person(7, "Golf", Facts(CrewMedicalStatus.PendingUpdate), Aurora),
        ];
    }

    private static string Found(WorkforceFilter filter) => string.Concat(Company().Where(p => filter.Matches(p, Today)).Select(p => p.Name[0]));

    [Fact]
    public void TheNextJoining_IsTheEarliestToCome_AndAnOldPlanNeverHidesIt()
    {
        Assert.Equal(15, Days(Plan(40), Plan(15), Plan(-50)));
        Assert.Equal(0, Days(Plan(0), Plan(-1)));
        Assert.Equal(-3, Days(Plan(-50), Plan(-3)));
        Assert.Null(WorkforcePerson.NextOf([], Today));

        static int Days(params PlannedDeployment[] planned) => WorkforcePerson.NextOf(planned, Today)!.JoiningDate.DayNumber - Today.DayNumber;
    }

    [Fact]
    public void EachPreset_FindsItsCrew()
    {
        Assert.Equal("ABD", Found(new WorkforceFilter(Preset: WorkforcePreset.ReadyNow)));
        Assert.Equal("ABCE", Found(new WorkforceFilter(Preset: WorkforcePreset.JoiningSoon)));
        Assert.Equal("A", Found(new WorkforceFilter(Preset: WorkforcePreset.ReadyToJoin)));
        Assert.Equal("BC", Found(new WorkforceFilter(Preset: WorkforcePreset.NeedsAttention)));
        Assert.Equal("B", Found(new WorkforceFilter(Preset: WorkforcePreset.ExpiringSoon)));
    }

    [Fact]
    public void Filters_FindTheirCrew_AndCombine()
    {
        Assert.Equal("ABDFG", Found(new WorkforceFilter(VesselId: 1)));
        Assert.Equal("ABF", Found(new WorkforceFilter(JoiningVesselId: 1)));
        Assert.Equal("CDE", Found(new WorkforceFilter(Text: "borealis")));
        Assert.Equal("D", Found(new WorkforceFilter(Text: "test delta")));
        Assert.Equal("ABCDEFG", Found(new WorkforceFilter(Position: "OILER")));
        Assert.Equal("", Found(new WorkforceFilter(Position: "Oil")));
        Assert.Equal("CG", Found(new WorkforceFilter(Blocker: WorkforceBlockerKind.NotCleared)));
        Assert.Equal("F", Found(new WorkforceFilter(OnJoining: JoiningReadiness.Overdue)));
        Assert.Equal("E", Found(new WorkforceFilter(Progress: WorkforceProgress.InTime)));
        Assert.Equal("CE", Found(new WorkforceFilter(JoiningFrom: Today, JoiningTo: Today.AddDays(9))));
        Assert.Equal("C", Found(new WorkforceFilter(JoiningVesselId: 2, Preset: WorkforcePreset.NeedsAttention)));
    }

    [Theory]
    [InlineData(WorkforceSort.Attention, false, "CBEADFG")]
    [InlineData(WorkforceSort.Joining, false, "FCEABDG")]
    [InlineData(WorkforceSort.Joining, true, "DABECFG")] // Without a joining last, whichever way.
    [InlineData(WorkforceSort.Name, true, "GFEDCBA")]
    [InlineData(WorkforceSort.Blocker, false, "CGEFBAD")]
    public void TheOrder_IsTheOneAsked(WorkforceSort sort, bool descending, string expected) =>
        Assert.Equal(expected, string.Concat(WorkforceBoard.Ordered(Company(), sort, descending, Today).Select(p => p.Name[0])));

    [Fact]
    public void TheSummary_CountsTheSameCrewAsTheFilters()
    {
        var summary = WorkforceBoard.Summary(Company(), 95, 0, Today);

        Assert.Equal((7, 4, 2, 1, 1), (summary.Crew, summary.JoiningSoon, summary.NeedsAttention, summary.ExpiringSoon, summary.Overdue));
        Assert.Equal(new WorkforceShareView(3, 7, 42.9m), summary.ReadyNow);
        Assert.Equal(new WorkforceShareView(1, 4, 25m), summary.ReadyToJoin);
        Assert.Equal(7, summary.Readiness.Sum(r => r.Count));
        Assert.Equal([("not-cleared", 2), ("no-record", 1), ("certificate-expired", 1), ("certificate-missing", 0), ("expires-before-joining", 1)],
            summary.Blockers.Select(b => (b.Code, b.Count)));
        Assert.Equal(
            [new WorkforceVesselView(Borealis, 2, 0, 2, Today.AddDays(3)), new WorkforceVesselView(Aurora, 2, 1, 1, Today.AddDays(20))],
            summary.Vessels);
        Assert.Equal((2, 3), (summary.Weeks.Sum(w => w.Ready), summary.Weeks.Sum(w => w.NotReady)));
    }

    [Fact]
    public void WithoutCrew_ThereIsNoPercentage()
    {
        var summary = WorkforceBoard.Summary([], 95, 0, Today);

        Assert.Null(summary.ReadyNow.Percent);
        Assert.Null(summary.ReadyToJoin.Percent);
        Assert.Empty(summary.Vessels);
    }

    [Theory]
    [InlineData(2026, 12, 28, 7)] // Monday.
    [InlineData(2026, 12, 30, 5)]
    [InlineData(2027, 1, 3, 1)] // Sunday.
    public void TheWeeks_AreTwelve_WithoutAGap_AndTheFirstStartsToday(int year, int month, int day, int firstDays)
    {
        var today = new DateOnly(year, month, day);
        var weeks = WorkforceBoard.WeeksFrom(today).ToList();

        Assert.Equal((12, today, firstDays), (weeks.Count, weeks[0].From, weeks[0].To.DayNumber - today.DayNumber + 1));
        Assert.All(weeks, w => Assert.Equal(DayOfWeek.Sunday, w.To.DayOfWeek));
        Assert.All(weeks.Zip(weeks.Skip(1)), pair => Assert.Equal(pair.First.To.AddDays(1), pair.Second.From));
    }

    [Fact]
    public void TheQuery_ReadsItsCodes_AndRefusesOthers()
    {
        var errors = new FieldErrors();
        var query = WorkforceListQuery.Create(
            new WorkforceListInput { Readiness = "expired", OnJoining = "overdue", Blocker = "not-cleared", Progress = "late", Preset = "needs-attention", Sort = "-crewId" }, errors)!;

        Assert.Equal(
            new WorkforceFilter(
                Readiness: ClearanceReadiness.Expired, OnJoining: JoiningReadiness.Overdue, Blocker: WorkforceBlockerKind.NotCleared,
                Progress: WorkforceProgress.Late, Preset: WorkforcePreset.NeedsAttention),
            query.Filter);
        Assert.Equal((WorkforceSort.CrewId, true, 1, 10), (query.Sort, query.Descending, query.Page, query.PageSize));

        Assert.Null(WorkforceListQuery.Create(
            new WorkforceListInput
            {
                Q = "a", Readiness = "unfit", OnJoining = "x", Blocker = "unfit", Progress = "x", Preset = "x", Sort = "x", Page = 0, PageSize = 51,
                JoiningFrom = Today, JoiningTo = Today.AddDays(-1), Position = new string('a', 101),
            },
            errors));
        Assert.Equal(
            ["blocker", "joiningTo", "onJoining", "page", "pageSize", "position", "preset", "progress", "q", "readiness", "sort"],
            errors.ToDictionary().Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheFile_HasWhatThePageShows_WithFormulasEscaped()
    {
        var text = Encoding.UTF8.GetString(WorkforceExport.Write(
        [
            new WorkforceRowView(
                1, "CRW-1", "=Alpha, Test", "Oiler", Aurora, new WorkforceJoiningView(Borealis, "Cook", Today.AddDays(9), 9, "expires-before-joining"),
                "ready-for-onboarding", new WorkforceBlockerView("expires-before-joining", "Medical Certificate", Today.AddDays(5), "crewing"), "late",
                new WorkforceRequestView(3, "MR-2026-000003", MedicalRequestStage.Scheduled, Today.AddDays(12)), true),
        ])).TrimStart('\uFEFF');

        Assert.Equal(
            "\"CRW-1\",\"'=Alpha, Test\",\"Oiler\",\"MV Aurora\",\"MV Borealis\",\"Cook\",\"2027-01-07\",\"9\",\"Ready for Onboarding\",\"Expires before Joining\","
            + "\"Certificate ends before joining\",\"Medical Certificate\",\"2027-01-03\",\"Crewing\",\"Won't finish in time\",\"MR-2026-000003\",\"2027-01-10\",\"Yes\"",
            text.Split("\r\n")[1]);
        Assert.Equal("export, filters blocker, search: 2 crew", WorkforceExport.Detail(new WorkforceFilter(Text: "Alpha", Blocker: WorkforceBlockerKind.NotCleared), 2));
        Assert.Equal("export: 0 crew", WorkforceExport.Detail(new WorkforceFilter(), 0));
    }
}
