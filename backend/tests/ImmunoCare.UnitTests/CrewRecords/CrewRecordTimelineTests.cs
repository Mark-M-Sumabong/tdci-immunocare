using System.Text;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>The hub's trends, bars, renewal gap, insights and files (crew-medical-records.md, decisions 10 and 12).</summary>
public sealed class CrewRecordTimelineTests
{
    private static readonly WorkingCalendar Calendar = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);
    private static readonly IReadOnlyList<ResolvedRequirement> Both = [new(Medical, true, true), new(FitToWork, true, true)];

    private static DateOnly D(int days) => Today.AddDays(days);

    private static DateTimeOffset Noon(int days) => new(D(days).ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(8));

    private static TimelineCertificate Cert(
        int id, int type, int issued, int? expires, CertificateState state = CertificateState.Current, int? replacedBy = null, int? replacedOn = null,
        string? withdrawn = null, int? withdrawnAt = null, CertificateOutcome? outcome = null, int crew = Crew) => new(
        id, crew, type, D(issued), expires is { } e ? D(e) : null, outcome, D(issued), state, replacedBy, replacedOn is { } r ? D(r) : null, withdrawn,
        withdrawnAt is { } w ? Noon(w) : null);

    private static TimelineExam Exam(int day, FitnessOutcome outcome = FitnessOutcome.FitToWork, int id = 1) => new(id, Crew, D(day), Noon(day), outcome);

    private static CrewRecordTimeline Line(TimelineCertificate[] certificates, TimelineExam[]? exams = null, TimelineUpdate[]? updates = null, IReadOnlyList<ResolvedRequirement>? needs = null) =>
        new(new CrewTimelineData([new TimelineCrew(Crew, needs ?? Both)], certificates, exams ?? [Exam(-400)], updates ?? [], Types), Calendar);

    [Fact]
    public void ARenewal_CountsFromItsOwnIssueDate_AndTheOldOneUntilThen()
    {
        // Expired ten days ago, renewed four days later.
        var line = Line(
        [
            Cert(1, Medical, -400, 300), Cert(2, FitToWork, -375, -10, CertificateState.Replaced, 3, -6), Cert(3, FitToWork, -6, 359),
        ]);

        Assert.Equal((0, 0, 0), (line.On(D(-500)).WithRecord, line.On(D(-500)).ValidClearances, line.On(D(-500)).Compliant));
        Assert.Equal((1, 1, 1), (line.On(D(-11)).WithRecord, line.On(D(-11)).ValidClearances, line.On(D(-11)).ActionRequired));
        Assert.Equal(1, line.On(D(-10)).ValidClearances);
        Assert.Equal((0, 0, 1), (line.On(D(-9)).ValidClearances, line.On(D(-9)).FitToWork, line.On(D(-9)).NonCompliant));
        Assert.Equal((1, 1, 1), (line.On(D(-6)).ValidClearances, line.On(D(-6)).FitToWork, line.On(D(-6)).Compliant));
    }

    [Fact]
    public void AWithdrawnClearance_CountsUntilTheUnfitExam_NotUntilItWasTypedIn()
    {
        var line = Line(
            [Cert(1, Medical, -300, 300), Cert(2, FitToWork, -300, 60, CertificateState.Withdrawn, withdrawn: WithdrawalReasons.LaterUnfit, withdrawnAt: -5)],
            [Exam(-300), Exam(-50, FitnessOutcome.Unfit, 2)]);

        Assert.Equal((1, 1), (line.On(D(-51)).ValidClearances, line.On(D(-51)).FitToWork));
        Assert.Equal((0, 0, 1), (line.On(D(-50)).ValidClearances, line.On(D(-50)).FitToWork, line.On(D(-50)).NonCompliant));
    }

    [Fact]
    public void OtherWithdrawals_CountUntilTheirDay_AndAMistakeNever()
    {
        var revoked = Line([Cert(1, FitToWork, -300, 60, CertificateState.Withdrawn, withdrawn: WithdrawalReasons.RevokedByIssuer, withdrawnAt: -20)]);
        var mistake = Line([Cert(1, FitToWork, -300, 60, CertificateState.Withdrawn, withdrawn: WithdrawalReasons.EnteredInError, withdrawnAt: -20)]);

        Assert.Equal((1, 0), (revoked.On(D(-21)).ValidClearances, revoked.On(D(-20)).ValidClearances));
        Assert.Equal(0, mistake.On(D(-21)).ValidClearances);
    }

    [Fact]
    public void AnUpdateRequest_IsPendingFromItsDayUntilTheDayItCloses()
    {
        var line = Line([], updates: [new TimelineUpdate(Crew, Noon(-10), Noon(-3)), new TimelineUpdate(Crew, Noon(-2), null), new TimelineUpdate(999, Noon(-10), null)]);

        Assert.Equal([0, 1, 1, 0, 1], new[] { -11, -10, -4, -3, 0 }.Select(d => line.On(D(d)).PendingUpdates));
    }

    [Fact]
    public void TheBars_CountWhoNeedsAType_AndWhoHasAValidOne()
    {
        var bars = Line(
            [Cert(1, Medical, -300, 0), Cert(2, FitToWork, -300, -1), Cert(3, Vaccination, -300, null), Cert(4, DrugTest, -9, null, outcome: CertificateOutcome.NotAcceptable)],
            needs: [.. Both, new ResolvedRequirement(Vaccination, false, Applies: false), new ResolvedRequirement(DrugTest, false, true)]).TypesOn(Today);

        // Undecided needs don't count, and a certificate with a problem isn't valid.
        Assert.Equal([(1, 1), (1, 0), (0, 0), (1, 0), (0, 0), (0, 0)], bars.Select(b => (b.Needed, b.Valid)));
    }

    [Fact]
    public void TheRenewalGap_IsTheDaysWithoutACertificate_OncePerRenewal()
    {
        var line = Line(
        [
            // Nine days late; an older one that was filed late points at the same renewal and doesn't count again.
            Cert(1, FitToWork, -400, -19, CertificateState.Replaced, 2, -10), Cert(2, FitToWork, -10, 300), Cert(3, FitToWork, -900, -500, CertificateState.Replaced, 2, -10),
            // In time: 0.
            Cert(4, Medical, -380, 20, CertificateState.Replaced, 5, -5), Cert(5, Medical, -5, 300),
            // A correction, one that never expired, and one renewed before the period.
            Cert(6, SpecialExam, -8, -1, CertificateState.Replaced, 7, -8), Cert(7, SpecialExam, -8, 200),
            Cert(8, Vaccination, -300, null, CertificateState.Replaced, 9, -4), Cert(9, Vaccination, -4, null),
            Cert(10, DrugTest, -300, -100, CertificateState.Replaced, 11, -60), Cert(11, DrugTest, -60, 100),
        ]);

        Assert.Equal(new RenewalGapFigures(4.5m, 2), line.RenewalGap(D(-29), Today));
        Assert.Equal(new RenewalGapFigures(40m, 1), line.RenewalGap(D(-60), D(-60)));
        Assert.Equal(new RenewalGapFigures(null, 0), line.RenewalGap(D(-59), D(-30)));
    }

    // ---- The dashboard ----

    [Theory]
    [InlineData(null, null, -29, 0, -59, -30)]
    [InlineData(-9, -3, -9, -3, -16, -10)]
    [InlineData(0, 0, 0, 0, -1, -1)]
    [InlineData(-365, 0, -365, 0, -731, -366)]
    public void TheRange_IsComparedWithTheSameNumberOfDaysBefore(int? from, int? to, int start, int end, int beforeStart, int beforeEnd)
    {
        var range = CrewRecordDashboard.Range(from is { } f ? D(f) : null, to is { } t ? D(t) : null, Today, new FieldErrors())!;

        Assert.Equal((D(start), D(end), D(beforeStart), D(beforeEnd)), (range.From, range.To, range.Previous.From, range.Previous.To));
    }

    [Theory]
    [InlineData(0, 1, "to")]
    [InlineData(-1, -2, "from")]
    [InlineData(-366, 0, "from")]
    public void ARangeInTheFuture_Backwards_OrTooLong_IsRefused(int from, int to, string field)
    {
        var errors = new FieldErrors();

        Assert.Null(CrewRecordDashboard.Range(D(from), D(to), Today, errors));
        Assert.Equal([field], errors.ToDictionary().Keys);
    }

    private static CrewRecordDashboardView Dashboard(CrewRecordCounts counts) =>
        CrewRecordDashboard.Build(counts, Line([Cert(1, Medical, -9, 300), Cert(2, FitToWork, -9, 300)], [Exam(-9)]), new DashboardRange(D(-29), Today), Today);

    [Fact]
    public void ATile_HasTodaysCount_AndItsTrend()
    {
        var view = Dashboard(new CrewRecordCounts(8, 7, 6, 2, 1, 5, 3, 3, 2, 95));

        Assert.Equal(new CrewTileView(3, 37.5m, new CrewTrendView(1, 0, 1, 12.5m)), view.Compliant);
        Assert.Equal((D(-29), Today, D(-59), D(-30)), (view.From, view.To, view.PreviousFrom, view.PreviousTo));
        Assert.Null(view.RenewalGap.ChangeDays);
    }

    [Fact]
    public void TheInsights_FollowTheFigures()
    {
        static string Told(CrewRecordCounts counts) => string.Join("; ", Dashboard(counts).Insights.Select(i => $"{i.Code} {i.Tone} {i.Count?.ToString() ?? i.Percent?.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}".TrimEnd()));

        Assert.Equal(
            "overall-compliance warning 37.5; non-compliant critical 2; expiring-soon warning 2; pending-updates info 1",
            Told(new CrewRecordCounts(8, 7, 6, 2, 1, 5, 3, 3, 2, 95)));
        Assert.Equal("overall-compliance positive 95.0; no-critical-issues positive", Told(new CrewRecordCounts(20, 20, 20, 0, 0, 20, 19, 1, 0, 95)));
        Assert.Equal("", Told(new CrewRecordCounts(0, 0, 0, 0, 0, 0, 0, 0, 0, 95)));
    }

    // ---- The files ----

    private static string[] Lines(byte[] file) => Encoding.UTF8.GetString(file).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void TheExport_HasStatusLevelColumnsOnly_AndNoFormula()
    {
        var facts = new CrewRecordFacts(CrewMedicalStatus.FitWithRestrictions, false, false, D(20), null, D(20), D(20));
        var file = Lines(CrewRecordExport.Write(
            new CrewRecordExportData(
                [new CrewRecordRow(Crew, "=CRW-1", "O\"Neil", "Ana", "@Cook", 3, "+MV Test", DeploymentStatus.Onboard, facts, false), new CrewRecordRow(9, "CRW-2", "Reyes", "Ben", "Oiler", null, null, null, null, false)],
                new Dictionary<int, IReadOnlyList<CrewCertificate>>
                {
                    [Crew] =
                    [
                        Certificate(Medical, D(-300), D(20), "SECRET-1"), Certificate(FitToWork, D(-300), D(-1)), Certificate(DrugTest, D(-9), D(90), outcome: CertificateOutcome.NotAcceptable),
                        Certificate(Other, D(-9), D(40)), Certificate(Other, D(-9)),
                    ],
                },
                new Dictionary<int, IReadOnlyList<ResolvedRequirement>> { [Crew] = [.. Both, new(Vaccination, false, Applies: false)], [9] = Both },
                Types),
            Today));

        Assert.Equal(3, file.Length);
        Assert.Equal(
            "\"Crew ID\",\"Crew Name\",\"Rank\",\"Vessel\",\"Medical Status\",\"Compliance\",\"Next Expiry\"," + string.Join(',', Types.Select(t => $"\"{t.Name} Status\",\"{t.Name} Expiry\"")),
            file[0]);
        // A failed drug test that isn't required leaves no trace; of two other certificates, the one valid longest.
        Assert.Equal(
            $"\"'=CRW-1\",\"O\"\"Neil, Ana\",\"'@Cook\",\"'+MV Test\",\"Fit with Restrictions\",\"Action Required\",\"{D(20):yyyy-MM-dd}\"," +
            $"\"Expiring\",\"{D(20):yyyy-MM-dd}\",\"Expired\",\"{D(-1):yyyy-MM-dd}\",\"To be confirmed\",\"\",\"\",\"\",\"\",\"\",\"Valid\",\"\"",
            file[1]);
        Assert.Equal("\"CRW-2\",\"Reyes, Ben\",\"Oiler\",\"\",\"No Record\",\"Non-Compliant\",\"\",\"Missing\",\"\",\"Missing\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\"", file[2]);
    }

    [Fact]
    public void TheExportsAuditText_NamesTheFilters_NeverTheirValues()
    {
        Assert.Equal("export: 9 crew", CrewRecordExport.Detail(new CrewRecordFilter(), 9));
        Assert.Equal("export, 2 selected: 2 crew", CrewRecordExport.Detail(new CrewRecordFilter(CrewIds: [1, 2]), 2));
        Assert.Equal("export, filters status, vessel, search: 1 crew", CrewRecordExport.Detail(new CrewRecordFilter("Aquino", CrewMedicalStatus.Unfit, 3), 1));
    }

    [Fact]
    public void TheComplianceReport_HasTheScreensFigures()
    {
        var file = Lines(ComplianceReport.Write(Dashboard(new CrewRecordCounts(8, 7, 6, 2, 1, 5, 3, 3, 2, 95))));

        Assert.Equal($"\"Section\",\"Measure\",\"Value today ({Today:yyyy-MM-dd})\",\"Out Of\",\"Percent\",\"Value on {Today:yyyy-MM-dd}\",\"Value on {D(-30):yyyy-MM-dd}\"", file[0]);
        Assert.Contains("\"Compliance\",\"Compliant\",\"3\",\"8\",\"37.5\",\"1\",\"0\"", file);
        Assert.Contains("\"Compliance\",\"Target\",\"\",\"\",\"95\",\"\",\"\"", file);
        Assert.Contains("\"Certificates\",\"Medical Certificate\",\"1\",\"1\",\"100.0\",\"\",\"\"", file);
        Assert.Contains("\"Certificates\",\"Other Certificate\",\"0\",\"0\",\"Not required\",\"\",\"\"", file);
        Assert.All(file, line => Assert.Equal(6, line.Split("\",\"").Length - 1));
    }
}
