using System.Text;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>
/// The Compliance Report's figures against a count by hand (crew-medical-records.md, H1, H2 and H7). Six crew who each need a
/// medical certificate and a clearance (critical) and a vaccination (not critical); days are from today.
/// </summary>
public sealed class ComplianceBoardTests
{
    private const int Aurora = 10;
    private const int Borealis = 20;
    private const int OtherClinic = 4;

    private static readonly WorkingCalendar Calendar = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);
    private static readonly IReadOnlyList<ResolvedRequirement> Needs = [new(Medical, true, true), new(FitToWork, true, true), new(Vaccination, false, true)];

    private static DateOnly D(int days) => Today.AddDays(days);

    private static CrewRecordRow Row(int id, string name, int? vessel) => new(
        id, $"CRW-{id:00000}", name, "Test", "Cook", vessel, vessel == Aurora ? "MV Aurora" : vessel is null ? null : "MV Borealis",
        vessel is null ? null : DeploymentStatus.Onboard, null, false, NextReviewOn: id == 1 ? D(90) : null);

    private static TimelineCertificate Cert(int crew, int type, int? expires, CertificateOutcome? outcome = null) => new(
        (crew * 10) + type, crew, type, D(-100), expires is { } e ? D(e) : null, outcome, D(-100), CertificateState.Current, null, null, null, null);

    private static TimelineExam Exam(int crew) => new(crew, crew, D(-100), new DateTimeOffset(D(-100).ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero), FitnessOutcome.FitToWork);

    private static readonly ComplianceBoard Board = new(
        [Row(1, "Alpha", Aurora), Row(2, "Bravo", Aurora), Row(3, "Charlie", Borealis), Row(4, "Delta", Borealis), Row(5, "Echo", null), Row(6, "Foxtrot", Borealis)],
        new CrewTimelineData(
            [.. Enumerable.Range(1, 6).Select(id => new TimelineCrew(id, Needs))],
            [
                Cert(1, Medical, 200), Cert(1, FitToWork, 200), Cert(1, Vaccination, 300),
                Cert(2, Medical, 30), Cert(2, FitToWork, 200), Cert(2, Vaccination, null),
                // 31 days is not "expiring", and a certificate nobody needs counts nowhere.
                Cert(3, Medical, 31), Cert(3, FitToWork, 200), Cert(3, SpecialExam, 3),
                Cert(4, Medical, -1), Cert(4, FitToWork, 200), Cert(4, Vaccination, 300),
                // One whose outcome isn't acceptable reads as missing.
                Cert(5, Vaccination, 300, CertificateOutcome.NotAcceptable),
                Cert(6, Medical, 200), Cert(6, FitToWork, 0), Cert(6, Vaccination, -5),
            ],
            [Exam(1), Exam(2), Exam(3), Exam(4), Exam(6)], [], Types),
        new ComplianceExtras(
            new Dictionary<int, int> { [1] = Clinic, [2] = Clinic, [3] = OtherClinic, [4] = OtherClinic }, new HashSet<int> { 4, 5 }, 95),
        Calendar, Today);

    private static ComplianceFilter Filter(ComplianceScope? scope = null)
    {
        var errors = new FieldErrors();
        return ComplianceFilter.Create(scope ?? new ComplianceScope(), Today, errors) ?? throw new InvalidOperationException(string.Join(", ", errors.ToDictionary().Keys));
    }

    private static string Names(ComplianceScope scope) => string.Concat(Board.Matching(Filter(scope)).Select(p => p.Name[0]));

    [Fact]
    public void TheCategories_AreExclusive_AndAddUp()
    {
        var report = Board.Report(Filter());

        Assert.Equal(
            [("compliant", 1, 16.7m), ("expiring-soon", 1, 16.7m), ("action-required", 2, 33.3m), ("non-compliant", 2, 33.3m)],
            report.Categories.Select(c => (c.Category, c.Count, c.Percent!.Value)));
        Assert.Equal(report.TotalCrew, report.Categories.Sum(c => c.Count));
        Assert.Equal(("A", "B", "CF", "DE"), (
            Names(new ComplianceScope(Category: "compliant")), Names(new ComplianceScope(Category: "expiring-soon")),
            Names(new ComplianceScope(Category: "action-required")), Names(new ComplianceScope(Category: "non-compliant"))));
    }

    [Fact]
    public void TheTiles_AndTheirTrends_MatchTheHandCount()
    {
        var report = Board.Report(Filter());
        static (int, decimal?, int, decimal?) Of(CrewTileView tile) => (tile.Count, tile.Percent, tile.Trend.Change, tile.Trend.ChangePoints);

        // Thirty days earlier Bravo was compliant too, and Delta's and Foxtrot's certificates were only expiring.
        Assert.Equal((D(-29), D(0), D(-59), D(-30)), (report.From, report.To, report.PreviousFrom, report.PreviousTo));
        Assert.Equal((1, 16.7m, -1, -16.7m), Of(report.Compliant));
        Assert.Equal((5, 83.3m, 0, 0m), Of(report.ValidClearances));
        Assert.Equal((2, 33.3m, 0, 0m), Of(report.ExpiringSoon));
        Assert.Equal((4, 66.7m, 2, 33.3m), Of(report.NeedsAction));
        Assert.Equal((0, null), (report.PendingUpdates.Count, report.RenewalGap.AverageDays));
        Assert.Equal(95, report.TargetPercent);
    }

    [Fact]
    public void TheBarsAndVessels_MatchTheHandCount_AndTheVesselsAddUp()
    {
        var report = Board.Report(Filter());

        Assert.Equal([(6, 4, 66.7m), (6, 5, 83.3m), (6, 3, 50m)], report.Certificates.Where(c => c.Needed > 0).Select(c => (c.Needed, c.Valid, c.Percent!.Value)));
        Assert.Equal(
            [("MV Aurora", 2, 1, 1, 0, 0, 50m), ("MV Borealis", 3, 0, 0, 2, 1, 0m), (null, 1, 0, 0, 0, 1, 0m)],
            report.Vessels.Select(v => (v.Name, v.Total, v.Compliant, v.ExpiringSoon, v.ActionRequired, v.NonCompliant, v.Percent!.Value)));
        Assert.Equal((6, 1, 1, 2, 2, (decimal?)16.7m), (
            report.VesselTotal.Total, report.VesselTotal.Compliant, report.VesselTotal.ExpiringSoon, report.VesselTotal.ActionRequired, report.VesselTotal.NonCompliant, report.VesselTotal.Percent));
    }

    [Fact]
    public void TheAtRiskList_StartsWithTheExpired_AndEndsOnDayThirty()
    {
        var rows = Board.AtRisk(Filter());

        Assert.Equal(
            [("Foxtrot, Test", "VACCINATION", -5, false), ("Delta, Test", "MEDICAL_CERTIFICATE", -1, true), ("Foxtrot, Test", "FIT_TO_WORK_CLEARANCE", 0, false), ("Bravo, Test", "MEDICAL_CERTIFICATE", 30, false)],
            rows.Select(r => (r.Name, r.TypeCode, r.DaysLeft, r.RequestOpen)));
        Assert.Equal(["Delta, Test", "Bravo, Test"], Board.AtRisk(Filter(new ComplianceScope(CertificateType: "medical_certificate"))).Select(r => r.Name));
    }

    [Fact]
    public void TheFilters_NarrowEveryPart()
    {
        Assert.Equal("AB", Names(new ComplianceScope(Vessel: "10")));
        Assert.Equal("E", Names(new ComplianceScope(Vessel: "none")));
        Assert.Equal("CD", Names(new ComplianceScope(Clinic: OtherClinic)));
        Assert.Equal("", Names(new ComplianceScope(CertificateType: "DRUG_TEST")));
        Assert.Equal("D", Names(new ComplianceScope(Vessel: "20", Clinic: OtherClinic, Category: "non-compliant")));

        var report = Board.Report(Filter(new ComplianceScope(Vessel: "10", CertificateType: "VACCINATION")));
        Assert.Equal((2, 1, 50m), (report.TotalCrew, report.Compliant.Count, report.Compliant.Percent!.Value));
        Assert.Equal(("VACCINATION", 2, 2), (Assert.Single(report.Certificates).TypeCode, report.Certificates[0].Needed, report.Certificates[0].Valid));

        var nobody = Board.Report(Filter(new ComplianceScope(CertificateType: "DRUG_TEST")));
        Assert.Equal((0, null), (nobody.TotalCrew, nobody.Compliant.Percent));
        Assert.Empty(nobody.Insights);
    }

    [Theory]
    [InlineData("vessel")]
    [InlineData("category")]
    [InlineData("certificateType")]
    [InlineData("to")]
    [InlineData("from")]
    public void AWrongFilter_IsNamed(string field)
    {
        var errors = new FieldErrors();
        var scope = field switch
        {
            "vessel" => new ComplianceScope(Vessel: "-3"),
            "category" => new ComplianceScope(Category: "1"),
            "certificateType" => new ComplianceScope(CertificateType: new string('A', 200)),
            "to" => new ComplianceScope(To: D(1)),
            _ => new ComplianceScope(From: D(-366), To: D(0)),
        };

        Assert.Null(ComplianceFilter.Create(scope, Today, errors));
        Assert.Equal([field], errors.ToDictionary().Keys);
    }

    [Fact]
    public void TheInsights_SayWhatTheFiguresSay()
    {
        var report = Board.Report(Filter());

        Assert.Equal(
            [
                new ComplianceInsightView("overall-compliance", "warning", 6, 16.7m, -16.7m),
                new ComplianceInsightView("expiring-soon", "warning", 2),
                new ComplianceInsightView("lowest-vessel", "info", Percent: 0m, Vessel: "MV Borealis"),
            ],
            report.Insights);
        // Delta's request is open; Echo's too, but nothing of Echo's is expiring.
        Assert.Equal(
            [
                new ComplianceInsightView("resolve-non-compliant", "critical", 2), new ComplianceInsightView("renew-expiring", "warning", 2),
                new ComplianceInsightView("coordinate-clinics", "info", 1),
            ],
            report.Recommendations);
        Assert.Equal("Overall compliance is 16.7% (-16.7 points against the period before).", ComplianceFiles.Of(report.Insights[0]));
        Assert.Equal("Follow up with the clinics: 1 crew member with a certificate at risk has an open medical request.", ComplianceFiles.Of(report.Recommendations[2]));
        Assert.DoesNotContain(Board.Report(Filter(new ComplianceScope(Vessel: "10"))).Insights, i => i.Code == "lowest-vessel");
    }

    [Fact]
    public void OneCrewMember_ShowsReadinessOnly()
    {
        var foxtrot = Board.Crew(6)!;
        Assert.Equal(("action-required", 2, 3, (decimal?)66.7m, D(-5)), (foxtrot.Category, foxtrot.Valid, foxtrot.Required, foxtrot.Percent, foxtrot.NextExpiry!.Value));
        Assert.Equal(["valid", "expiring", "expired"], foxtrot.Certificates.Select(c => c.Status));

        var echo = Board.Crew(5)!;
        Assert.Equal(("no-record", "non-compliant", 0, true), (echo.MedicalStatus, echo.Category, echo.Valid, echo.RequestOpen));
        Assert.Equal(["missing", "missing", "missing"], echo.Certificates.Select(c => c.Status));
        Assert.Null(echo.Vessel);
        Assert.Null(Board.Crew(99));
    }

    [Fact]
    public void TheCsv_HasEveryone_AndNoFormula()
    {
        var row = Row(7, "=Evil", null);
        var board = new ComplianceBoard(
            [Row(1, "Alpha", Aurora), row], new CrewTimelineData([new(1, Needs), new(7, Needs)], [Cert(1, Medical, 200)], [Exam(1)], [], Types),
            new ComplianceExtras(new Dictionary<int, int>(), new HashSet<int>(), 95), Calendar, Today);
        var lines = Encoding.UTF8.GetString(ComplianceFiles.Csv(board.People)).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.Contains("Certificates Valid", lines[0], StringComparison.Ordinal);
        Assert.Contains(lines, l => l.Contains("'=Evil", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("MV Aurora", StringComparison.Ordinal) && l.Contains("Non-Compliant", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AScope_IsStoredTidied_AndReadBack()
    {
        var asked = new ComplianceScope(Vessel: " NONE ", CertificateType: "vaccination", Category: "EXPIRING-SOON");
        var tidy = Filter(asked).Tidy(asked);

        Assert.Equal("""{"vessel":"none","certificateType":"VACCINATION","category":"expiring-soon"}""", tidy.ToJson());
        Assert.Equal(tidy, ComplianceScope.Stored(tidy.ToJson()));
        Assert.Equal(", filters vessel, certificate, category", Filter(asked).Names());
    }
}
