using System.Text;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Tracking;

/// <summary>The CSV export's escaping, columns and texts (medical-request-tracking.md, decision 9).</summary>
public sealed class TrackingExportTests
{
    private static readonly WorkingCalendar Calendar = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);

    [Theory]
    [InlineData(null, "\"\"")]
    [InlineData("", "\"\"")]
    [InlineData("Santos, Ana", "\"Santos, Ana\"")]
    [InlineData("Al \"Bo\" Cruz", "\"Al \"\"Bo\"\" Cruz\"")]
    [InlineData("two\r\nlines", "\"two\r\nlines\"")]
    [InlineData("a=b", "\"a=b\"")]
    [InlineData("=1+1", "\"'=1+1\"")]
    [InlineData("+63 2 8812", "\"'+63 2 8812\"")]
    [InlineData("-2", "\"'-2\"")]
    [InlineData("@SUM(A1)", "\"'@SUM(A1)\"")]
    [InlineData("\t=1", "\"'\t=1\"")]
    [InlineData("\r=1", "\"'\r=1\"")]
    [InlineData("\n=1", "\"'\n=1\"")]
    [InlineData("=\"x\",\"y\"", "\"'=\"\"x\"\",\"\"y\"\"\"")]
    public void EveryValue_IsQuoted_AndNoneCanStartAFormula(string? value, string expected) => Assert.Equal(expected, CsvWriter.Field(value));

    [Fact]
    public void TheFile_StartsWithAByteOrderMark_AndKeepsItsCharacters()
    {
        var file = CsvWriter.Write(["A", "B"], [["Peña", null]]);
        Assert.Equal([0xEF, 0xBB, 0xBF], file[..3]);
        Assert.Equal("\"A\",\"B\"\r\n\"Peña\",\"\"\r\n", Encoding.UTF8.GetString(file[3..]));
    }

    [Fact]
    public void ARow_FillsEveryColumn_OnTheCompanysDays()
    {
        // 00:30 on the 8th in Manila is still the 7th in UTC.
        var requested = new DateTimeOffset(2026, 12, 7, 16, 30, 0, TimeSpan.Zero);
        var completed = requested.AddDays(7);
        IReadOnlyList<StatusChangeView> history =
        [
            new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, requested, 7),
            new(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, requested.AddHours(2), 9),
            new(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, requested.AddDays(1), 7),
            new(MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress, requested.AddDays(2), 7),
            new(MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, requested.AddDays(3), 7),
            new(MedicalRequestStage.ForReview, MedicalRequestStage.Completed, completed, 9),
        ];
        var row = new TrackingRow(5, "IMC-REQ-2026-000005", MedicalRequestStage.Completed, 458, " Santos ", "Ana", "CR-458", 1, "PEME", 4, "WellCare",
            new DateOnly(2026, 12, 9), new TimeOnly(9, 30), 7, "Bea Cruz", requested);
        var facts = new TrackingFacts(5, requested, history, new RequestIssueFacts(
            SlaCalculator.FactsFor(MedicalRequestStage.Completed, history, requested, completed, 5, requested.AddDays(3)), row.AppointmentDate, "Asia/Manila", false, null, [], []));

        var values = TrackingExport.Row(row, facts, new TrackingExportFacts(5, "HR", new DateOnly(2026, 12, 20), completed, 4.6499m), Calendar, completed.AddDays(1));

        Assert.Equal(TrackingExport.Columns.Count, values.Count);
        Assert.Equal(
            ["IMC-REQ-2026-000005", "CR-458", "Santos, Ana", "PEME", "HR", "WellCare", "2026-12-09", "09:30", "Completed", null, "100",
                "2026-12-08", "2026-12-20", "2026-12-15", "Met", "4.6", "Bea Cruz", ""],
            values);
    }

    [Fact]
    public void AnOpenRequest_ShowsItsStepAndIssues()
    {
        var requested = new DateTimeOffset(2026, 11, 2, 1, 0, 0, TimeSpan.Zero);
        var row = new TrackingRow(6, "R", MedicalRequestStage.PendingApproval, 458, "Santos", "Ana", "CR", 1, "PEME", null, null, null, null, null, null, requested);
        var facts = new TrackingFacts(6, requested, [new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, requested, 7)],
            new RequestIssueFacts(new SlaFacts(row.Stage, null, requested, null, 5), null, null, true, null, [], []));

        var values = TrackingExport.Row(row, facts, new TrackingExportFacts(6, "HR", new DateOnly(2026, 12, 20), null, null), Calendar, requested.AddDays(30))
            .Zip(TrackingExport.Columns).ToDictionary(p => p.Second, p => p.First);

        Assert.Equal(("Pending Approval", "17", "Not Started"), (values["Status"], values["Progress %"], values["SLA Status"]));
        Assert.False(string.IsNullOrEmpty(values["Current Step"]));
        Assert.Equal("Escalation open; Approval overdue", values["Issues"]);
        Assert.Null(values["Turnaround (working days)"]);
        Assert.Null(values["Clinic"]);
    }

    /// <summary>What decision 9 leaves out, by the columns' names.</summary>
    [Fact]
    public void NoColumn_HoldsTheOutcomeACostOrADocument() =>
        Assert.DoesNotContain(TrackingExport.Columns, c => new[] { "clear", "result", "fit", "cost", "amount", "document", "remark" }.Any(w => c.Contains(w, StringComparison.OrdinalIgnoreCase)));

    [Fact]
    public void EveryStatusSlaAndIssue_HasItsText()
    {
        Assert.All(Enum.GetValues<MedicalRequestStage>(), s => Assert.DoesNotMatch("[a-z][A-Z]", TrackingExport.Status(s)));
        Assert.All(Enum.GetValues<SlaStatus>(), s => Assert.DoesNotMatch("[a-z][A-Z]", TrackingExport.Sla(s)));
        Assert.All(
            typeof(RequestIssueCodes).GetFields().Select(f => (string)f.GetRawConstantValue()!),
            code => Assert.DoesNotContain("-", TrackingExport.Issue(code)));
    }
}
