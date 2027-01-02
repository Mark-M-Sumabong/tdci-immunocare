using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Reports;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Reports;

/// <summary>Reports &amp; Analytics' periods and sums (reports-analytics.md, section 3). Today is 2 January 2027.</summary>
public sealed class ReportTests
{
    private static readonly DateOnly Today = new(2027, 1, 2);
    private static readonly IReadOnlyList<NamedReference> Purposes = [new(1, "PEME"), new(2, "Vaccination"), new(3, "Other")];

    private static ReportPeriod Period(string? from = null, string? to = null)
    {
        var errors = new FieldErrors();
        var period = ReportPeriod.Create(from, to, Today, errors);
        Assert.True(errors.IsEmpty);
        return period!;
    }

    private static DateOnly Month(int year, int month) => new(year, month, 1);

    [Fact]
    public void WithoutMonths_ThePeriodIsTheLastSixFullOnes_AndTheChartEndsWithThisMonth()
    {
        var period = Period();

        Assert.Equal((Month(2026, 7), Month(2026, 12), 6, false), (period.From, period.To, period.Count, period.IncludesThisMonth));
        Assert.Equal((Month(2026, 1), Month(2026, 6)), (period.PreviousFrom, period.PreviousTo));
        Assert.Equal((7, Month(2027, 1)), (period.ChartMonths.Count, period.ChartMonths[^1]));
    }

    [Theory]
    [InlineData("2026-03", "2026-05", 3, "2026-05", false)]
    [InlineData("2027-01", "2027-01", 1, "2027-01", true)]
    [InlineData("2025-02", "2027-01", 24, "2027-01", true)]
    [InlineData("2022-01", "2022-01", 1, "2022-01", false)]
    [InlineData(" 2026-12 ", "2026-12", 2, "2027-01", false)]
    public void AChosenPeriod_HasItsMonths(string from, string to, int shown, string lastShown, bool includesThisMonth)
    {
        var period = Period(from, to);
        Assert.Equal((shown, lastShown, includesThisMonth), (period.ChartMonths.Count, ReportPeriod.Text(period.ChartMonths[^1]), period.IncludesThisMonth));
    }

    [Theory]
    [InlineData("2026-07", null, "to")]
    [InlineData(null, "2026-07", "from")]
    [InlineData("2026-13", "2026-12", "from")]
    [InlineData("2026-1", "December", "from,to")]
    [InlineData("2026-12", "2027-02", "to")]
    [InlineData("2026-12", "2026-11", "to")]
    [InlineData("2025-01", "2027-01", "to")]
    [InlineData("2021-12", "2022-01", "from")]
    public void AWrongPeriod_NamesItsField(string? from, string? to, string fields)
    {
        var errors = new FieldErrors();
        Assert.Null(ReportPeriod.Create(from, to, Today, errors));
        Assert.Equal(fields, string.Join(',', errors.ToDictionary().Keys.Order()));
    }

    private static readonly ReportVolumeCount[] Counts =
    [
        new(Month(2026, 10), 1, null, 50),
        new(Month(2026, 10), 1, RequestSlaOutcome.Completed, 7),
        new(Month(2026, 11), 1, null, 4),
        new(Month(2026, 12), 1, null, 3),
        new(Month(2026, 12), 2, null, 2),
        new(Month(2026, 12), 1, RequestSlaOutcome.Completed, 5),
        new(Month(2026, 12), 1, RequestSlaOutcome.Rejected, 1),
        new(Month(2026, 12), 2, RequestSlaOutcome.Cancelled, 6),
        new(Month(2027, 1), 3, null, 9),
    ];

    [Fact]
    public void Volume_AddsUpThePeriod_AndLeavesTheRunningMonthOut()
    {
        var view = ReportQueryService.Volume(Period("2026-12", "2026-12"), Counts, 8, Purposes);

        Assert.Equal(new ReportPeriodView("2026-12", "2026-12", "2026-11", "2026-11"), view.Period);
        Assert.Equal((new ReportCountsView(5, 5, 1, 6), new ReportCountsView(4, 0, 0, 0), 8), (view.Totals, view.Previous, view.OpenNow));
        Assert.Equal(
            [new("2026-12", false, true, new(5, 5, 1, 6)), new("2027-01", true, false, new(9, 0, 0, 0))],
            view.Months);
        // "Other" only has requests in the running month.
        Assert.Equal([new(1, "PEME", new(3, 5, 1, 0)), new(2, "Vaccination", new(2, 0, 0, 6))], view.Purposes);
    }

    [Fact]
    public void APeriodWithThisMonth_CountsIt_AndIsntCompared()
    {
        var view = ReportQueryService.Volume(Period("2026-11", "2027-01"), Counts, 8, Purposes);

        Assert.Equal(new ReportPeriodView("2026-11", "2027-01", null, null), view.Period);
        Assert.Equal((new ReportCountsView(18, 5, 1, 6), (ReportCountsView?)null), (view.Totals, view.Previous));
        Assert.Equal([false, false, true], view.Months.Select(m => m.SoFar));
        Assert.All(view.Months, m => Assert.True(m.InPeriod));
    }

    [Fact]
    public void Readiness_IsTheDashboardsTrend_WithGapsBeforeTheFirstRecord()
    {
        ReadinessTrendPoint[] trend = [new("2026-11", 40, 90), new("2026-12", 55.5, 90), new("2027-01", 60, 90)];

        var view = ReportQueryService.Readiness(Period("2026-10", "2026-12"), trend, 90);
        Assert.Equal((55.5, (double?)null, 90), (view.ReadyPercent, view.PreviousReadyPercent, view.TargetPercent));
        Assert.Equal(
            [new("2026-10", false, true, null), new("2026-11", false, true, 40), new("2026-12", false, true, 55.5), new("2027-01", true, false, 60)],
            view.Months);

        Assert.Equal(40, ReportQueryService.Readiness(Period("2026-12", "2026-12"), trend, 90).PreviousReadyPercent);
        var running = ReportQueryService.Readiness(Period("2027-01", "2027-01"), trend, 90);
        Assert.Equal((60, (double?)null), (running.ReadyPercent, running.PreviousReadyPercent));
    }
}
