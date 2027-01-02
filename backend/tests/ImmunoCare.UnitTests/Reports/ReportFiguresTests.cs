using System.Text;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Reports;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Reports;

/// <summary>Performance, clinics, cost and their files (reports-analytics.md, 3.2). Today is 2 January 2027; a rate or median needs three requests.</summary>
public sealed class ReportFiguresTests
{
    private const int Minimum = 3;
    private static readonly DateOnly Jan = new(2027, 1, 1);
    private static readonly DateOnly Dec = new(2026, 12, 1);
    private static readonly DateOnly Nov = new(2026, 11, 1);
    private static readonly ReportPeriod December = new(Dec, Dec, Jan);
    private static readonly IReadOnlyList<NamedReference> Purposes = [new(1, "PEME"), new(2, "=Vaccination")];
    private static readonly IReadOnlyList<NamedReference> Clinics = [new(1, "Few"), new(2, "Most"), new(3, "Enough"), new(4, "Idle")];

    private static ReportCompleted Done(DateOnly month, decimal? days, bool? met = true, int? clinic = 2, decimal? clinicDays = null) =>
        new(month, clinic, met is { } m ? (m ? RequestSlaResult.Met : RequestSlaResult.Breached) : null, days, clinicDays);

    [Theory]
    [InlineData(new double[0], null)]
    [InlineData(new[] { 7.0 }, 7.0)]
    [InlineData(new[] { 60.0, 1, 2 }, 2.0)]
    [InlineData(new[] { 4.0, 1, 60, 2 }, 3.0)]
    public void AMedian_IsTheMiddle_WhateverTheSlowestTook(double[] values, double? expected) =>
        Assert.Equal((decimal?)expected, ReportFigures.Median(values.Select(v => (decimal)v)));

    [Fact]
    public void Performance_CountsThePeriod_AndComparesItWithTheOneBefore()
    {
        var view = ReportFigures.Performance(
            December,
            [
                Done(Dec, 2), Done(Dec, 4.26m), Done(Dec, 60, met: false), Done(Dec, null, met: null),
                Done(Nov, 1), Done(Nov, 1, met: false), Done(Nov, 9, met: false), Done(Jan, 100),
            ],
            [], Minimum);

        // The request whose times aren't known counts in neither.
        Assert.Equal((new ReportOnTimeView(2, 1, 67), 33, 4.3m, 1m), (view.OnTime, view.PreviousOnTimePercent, view.TurnaroundDays, view.PreviousTurnaroundDays));
        Assert.Equal(
            [new("2026-12", false, true, new(2, 1, 67)), new("2027-01", true, false, new(1, 0, null))],
            view.Months);
        Assert.Equal(Minimum, view.MinimumRequests);
    }

    [Fact]
    public void TooFewRequests_HaveCountsOnly()
    {
        var view = ReportFigures.Performance(December, [Done(Dec, 2), Done(Dec, 3)], [new(RequestMilestones.Approved, 1, 9, 1, 1, 0)], Minimum);

        Assert.Equal(new ReportOnTimeView(2, 0, null), view.OnTime);
        Assert.Null(view.TurnaroundDays);
        var approval = view.Steps.Single(s => s.Step == RequestMilestones.Approved);
        Assert.Equal(new ReportStepView(RequestMilestones.Approved, "Approval", 1, null, null, null, false), approval);
    }

    [Fact]
    public void APeriodWithThisMonth_IsntCompared()
    {
        var view = ReportFigures.Performance(new(Jan, Jan, Jan), [Done(Jan, 2), Done(Dec, 1), Done(Dec, 1), Done(Dec, 1)], [], Minimum);
        Assert.Equal((1, (int?)null, (decimal?)null), (view.OnTime.Met, view.PreviousOnTimePercent, view.PreviousTurnaroundDays));
    }

    [Fact]
    public void Steps_KeepTheWorkflowsOrder_AndMarkTheOneFurthestOverItsTarget()
    {
        static ReportStepFigures Step(string step, decimal target, params decimal[] days) =>
            new(step, days.Length, ReportFigures.Median(days)!.Value, target, days.Length, days.Count(d => d <= target));
        ReportStepFigures[] times =
        [
            Step(RequestMilestones.FitToWork, 0.5m, 0.5m, 0.5m, 0.5m),
            Step(RequestMilestones.ResultsClearance, 1, 1, 2.5m, 3),
            Step(RequestMilestones.Approved, 1, 1.2m, 1.2m, 0.1m),
            // Further over, but too few to say so.
            Step(RequestMilestones.ClinicScheduled, 1, 50, 50),
        ];

        var steps = ReportFigures.Performance(December, [], times, Minimum).Steps;

        Assert.Equal(StandardProcessDefinition.Steps.Select(s => s.Key), steps.Select(s => s.Step));
        Assert.Equal(new ReportStepView(RequestMilestones.ResultsClearance, "Results & Clearance", 3, 2.5m, 1m, 33, true), steps[4]);
        Assert.Equal((1.2m, false), (steps[1].MedianDays, steps[1].Slowest));
        Assert.Equal(0, steps[0].Requests);

        // Nobody is marked when every step keeps to its target.
        Assert.DoesNotContain(ReportFigures.Performance(December, [], [Step(RequestMilestones.Approved, 1, 1, 1, 1)], Minimum).Steps, s => s.Slowest);
    }

    [Fact]
    public void ClinicsWithTooFewRequests_ComeLast_WithCountsOnly()
    {
        ReportCompleted[] completed =
        [
            Done(Dec, 5, clinic: 1, clinicDays: 1), Done(Dec, 5, clinic: 1, clinicDays: 1, met: false),
            .. Enumerable.Repeat(Done(Dec, 4, clinic: 2, clinicDays: 2), 4), .. Enumerable.Repeat(Done(Dec, 3, clinic: 3), 3),
            Done(Nov, 1, clinic: 4), Done(Dec, 1, clinic: null),
        ];

        Assert.Equal(
            [
                new(2, "Most", 4, new(4, 0, 100), 2m, 4m),
                new(3, "Enough", 3, new(3, 0, 100), null, 3m),
                new(1, "Few", 2, new(1, 1, null), null, null),
            ],
            ReportFigures.Clinics(December, completed, Clinics, Minimum).Clinics);
    }

    private static readonly ReportEstimates[] Estimates =
    [
        new(Dec, 1, 2, "PHP", 1000.10m, 0.05m, 2), new(Dec, 1, 3, "PHP", 0m, 300m, 1), new(Dec, 2, 2, "PHP", 50m, 0m, 1),
        new(Dec, 1, 2, "USD", 10m, 0m, 1), new(Dec, 1, null, null, 0, 0, 3), new(Nov, 1, 2, "PHP", 20m, 0m, 1), new(Jan, 1, 2, "PHP", 7m, 0m, 1),
    ];

    [Fact]
    public void Cost_AddsUpToTheCentavo_PerCurrency_AndSaysWhatIsLeftOut()
    {
        var view = ReportFigures.Cost(December, Estimates, Purposes, Clinics, Minimum);

        Assert.Equal((8, 3), (view.Completed, view.LeftOut));
        Assert.Equal(["PHP", "USD"], view.Currencies.Select(c => c.Currency));
        var php = view.Currencies[0];
        // The median of 50.00, 300.00, 1,000.15 and 1,000.15.
        Assert.Equal(new ReportAmountsView(4, "2350.30", "2050.20", "300.10", "650.08"), php.Totals);
        Assert.Equal("20.00", php.Previous!.Total);
        Assert.Equal([("2026-12", true, "2350.30"), ("2027-01", false, "7.00")], php.Months.Select(m => (m.Month, m.InPeriod, m.Amounts.Total)));
        Assert.Equal([new(1, "PEME", new(3, "2300.30", "2000.20", "300.10", "1000.15")), new(2, "=Vaccination", new(1, "50.00", "50.00", "0.00", null))], php.Purposes);
        Assert.Equal([("Most", "2050.30"), ("Enough", "300.00")], php.Clinics!.Select(c => (c.Name, c.Amounts.Total)));
        Assert.Equal(("10.00", 1), (view.Currencies[1].Totals.Total, view.Currencies[1].Totals.Requests));
    }

    [Fact]
    public void Cost_WithoutComparingClinics_HasNone()
    {
        Assert.Null(ReportFigures.Cost(December, Estimates, Purposes, null, Minimum).Currencies[0].Clinics);
        var running = ReportFigures.Cost(new(Jan, Jan, Jan), Estimates, Purposes, null, Minimum);
        Assert.Equal(("7.00", (ReportAmountsView?)null), (running.Currencies[0].Totals.Total, running.Currencies[0].Previous));
    }

    private static string[] Lines(ReportFile file) => Encoding.UTF8.GetString(file.Content).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Files_HoldOneTable_OfThePeriodOnly()
    {
        var cost = ReportFigures.Cost(December, Estimates, Purposes, Clinics, Minimum);
        var months = ReportCsv.Cost(cost, "months");
        Assert.Equal("cost-months-2026-12-to-2026-12.csv", months.FileName);
        Assert.Equal(
            [
                "\"Month\",\"Currency\",\"Requests\",\"Estimated Total\",\"Company Share\",\"Crew Share\",\"Median per Request\"",
                "\"2026-12\",\"PHP\",\"4\",\"2350.30\",\"2050.20\",\"300.10\",\"650.08\"",
                "\"2026-12\",\"USD\",\"1\",\"10.00\",\"10.00\",\"0.00\",\"\"",
            ],
            Lines(months));
        // A name can't start a formula.
        Assert.StartsWith("\"'=Vaccination\",\"PHP\"", Lines(ReportCsv.Cost(cost, "purposes"))[2], StringComparison.Ordinal);
        Assert.StartsWith("\"Most\"", Lines(ReportCsv.Cost(cost, "clinics"))[1], StringComparison.Ordinal);

        var performance = ReportFigures.Performance(December, [Done(Dec, 2), Done(Dec, 2), Done(Dec, 2, met: false), Done(Jan, 1)], [], Minimum);
        Assert.Equal(["\"Month\",\"On Time\",\"Late\",\"On Time %\"", "\"2026-12\",\"2\",\"1\",\"67\""], Lines(ReportCsv.Performance(performance, "months")));
        Assert.Equal(7, Lines(ReportCsv.Performance(performance, "steps")).Length);

        var clinics = ReportCsv.ClinicList(ReportFigures.Clinics(December, [Done(Dec, 2, clinic: 1)], Clinics, Minimum));
        Assert.Equal(("clinics-2026-12-to-2026-12.csv", "\"Few\",\"1\",\"1\",\"0\",\"\",\"\",\"\""), (clinics.FileName, Lines(clinics)[1]));

        var readiness = ReportCsv.Readiness(new(December.View(), 55.5, null, 95, [new("2026-12", false, true, 55.5), new("2027-01", true, false, 60)]));
        Assert.Equal(["\"Month\",\"Ready Crew %\",\"Target %\"", "\"2026-12\",\"55.5\",\"95.0\""], Lines(readiness));

        var volume = new ReportVolumeView(December.View(), new(3, 2, 1, 0), null, 9, [new("2026-12", false, true, new(3, 2, 1, 0)), new("2027-01", true, false, new(9, 9, 9, 9))], [new(1, "PEME", new(3, 2, 1, 0))]);
        Assert.Equal("\"2026-12\",\"3\",\"2\",\"1\",\"0\"", Lines(ReportCsv.Volume(volume, "months"))[^1]);
        Assert.Equal("\"PEME\",\"3\",\"2\",\"1\",\"0\"", Lines(ReportCsv.Volume(volume, "purposes"))[^1]);
    }
}
