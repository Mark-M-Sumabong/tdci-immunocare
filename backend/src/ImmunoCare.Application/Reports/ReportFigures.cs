using System.Text.Json.Serialization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Reports;

// Performance, clinics and cost (docs/architecture/reports-analytics.md, 3.2): completed requests only, by the month they
// were completed. Medians, never averages, and no rate or median from fewer requests than the company's minimum.

/// <summary>A completed request as the reports see it: no number and no name.</summary>
public sealed record ReportCompleted(DateOnly Month, int? ClinicId, RequestSlaResult? Sla, decimal? OverallDays, decimal? ClinicDays);

/// <summary>One step over the requests completed, as the database worked it out: there are six rows per request.</summary>
/// <param name="TargetDays">The median of the requests' own targets.</param>
/// <param name="Known">How many of them it is known for whether the step was on time.</param>
public sealed record ReportStepFigures(string Step, int Requests, decimal MedianDays, decimal TargetDays, int Known, int OnTime);

/// <summary>Completed requests with the same estimate, which price lists make common.</summary>
/// <param name="Currency">Null without a complete estimate: none at all, an unpriced item, or no clinic.</param>
public sealed record ReportEstimates(DateOnly Month, int PurposeId, int? ClinicId, string? Currency, decimal Company, decimal Crew, int Count);

/// <param name="Met">Completed within the SLA. Requests whose SLA time isn't known are in neither count.</param>
/// <param name="OnTimePercent">Met of met and breached; left out with too few.</param>
public sealed record ReportOnTimeView(int Met, int Breached, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? OnTimePercent);

public sealed record ReportOnTimeMonthView(string Month, bool SoFar, bool InPeriod, ReportOnTimeView OnTime);

/// <param name="Requests">Completed requests whose step times are known.</param>
/// <param name="MedianDays">Working days; left out with too few requests, as the target and the share on time.</param>
/// <param name="TargetDays">The median of the requests' own targets, which may have changed in the period.</param>
/// <param name="Slowest">The step furthest over its target; none when every step keeps to it.</param>
public sealed record ReportStepView(
    string Step,
    string Name,
    int Requests,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? MedianDays,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? TargetDays,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? OnTimePercent,
    bool Slowest);

/// <param name="TurnaroundDays">Median working days from submission to completion; left out with too few requests.</param>
/// <param name="MinimumRequests">How many requests a rate or median needs.</param>
public sealed record ReportPerformanceView(
    ReportPeriodView Period,
    ReportOnTimeView OnTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PreviousOnTimePercent,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? TurnaroundDays,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? PreviousTurnaroundDays,
    int MinimumRequests,
    IReadOnlyList<ReportOnTimeMonthView> Months,
    IReadOnlyList<ReportStepView> Steps);

/// <param name="ClinicDays">Median working days from check-in to recorded results.</param>
public sealed record ReportClinicView(
    int ClinicId,
    string Name,
    int Completed,
    ReportOnTimeView OnTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? ClinicDays,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? TurnaroundDays);

/// <param name="Clinics">Those with a completed request; the ones with too few to compare come last.</param>
public sealed record ReportClinicsView(ReportPeriodView Period, int MinimumRequests, IReadOnlyList<ReportClinicView> Clinics);

/// <summary>Estimated amounts as text with two decimals, never a floating point number.</summary>
/// <param name="MedianTotal">The median per request; left out with too few requests.</param>
public sealed record ReportAmountsView(
    int Requests, string Total, string Company, string Crew, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MedianTotal);

public sealed record ReportCostMonthView(string Month, bool SoFar, bool InPeriod, ReportAmountsView Amounts);

public sealed record ReportCostGroupView(int Id, string Name, ReportAmountsView Amounts);

/// <summary>The estimates in one currency. Currencies are never added together.</summary>
/// <param name="Previous">Left out when the period isn't compared.</param>
/// <param name="Clinics">Left out for users who may not compare clinics.</param>
public sealed record ReportCurrencyView(
    string Currency,
    ReportAmountsView Totals,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReportAmountsView? Previous,
    IReadOnlyList<ReportCostMonthView> Months,
    IReadOnlyList<ReportCostGroupView> Purposes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReportCostGroupView>? Clinics);

/// <param name="Completed">All requests completed in the period.</param>
/// <param name="LeftOut">Those without a complete estimate: no amount holds them.</param>
public sealed record ReportCostView(ReportPeriodView Period, int Completed, int LeftOut, int MinimumRequests, IReadOnlyList<ReportCurrencyView> Currencies);

/// <summary>The sums, rates and medians. Pure.</summary>
public static class ReportFigures
{
    /// <summary>The process tracker's own standard names: a company's wording can differ per purpose, and a report adds purposes up.</summary>
    private static readonly IReadOnlyList<(string Key, string Name)> Steps = [.. StandardProcessDefinition.Steps.Select(s => (s.Key, s.Name))];

    public static ReportPerformanceView Performance(ReportPeriod period, IReadOnlyList<ReportCompleted> completed, IReadOnlyList<ReportStepFigures> steps, int minimum)
    {
        var now = completed.Where(c => period.Holds(c.Month)).ToList();
        var before = period.IncludesThisMonth ? [] : completed.Where(c => period.PreviousHolds(c.Month)).ToList();
        return new(
            period.View(),
            OnTime(now, minimum),
            OnTime(before, minimum).OnTimePercent,
            MedianDays(now.Select(c => c.OverallDays), minimum),
            MedianDays(before.Select(c => c.OverallDays), minimum),
            minimum,
            [.. period.ChartMonths.Select(m => new ReportOnTimeMonthView(ReportPeriod.Text(m), m == period.ThisMonth, period.Holds(m), OnTime(completed.Where(c => c.Month == m), minimum)))],
            StepViews(steps, minimum));
    }

    public static ReportClinicsView Clinics(ReportPeriod period, IReadOnlyList<ReportCompleted> completed, IReadOnlyList<NamedReference> clinics, int minimum)
    {
        var byClinic = completed.Where(c => period.Holds(c.Month)).ToLookup(c => c.ClinicId);
        return new(
            period.View(),
            minimum,
            [
                .. clinics.Select(c => (Clinic: c, Requests: byClinic[c.Id].ToList())).Where(c => c.Requests.Count > 0)
                    .Select(c => new ReportClinicView(
                        c.Clinic.Id,
                        c.Clinic.Name,
                        c.Requests.Count,
                        OnTime(c.Requests, minimum),
                        MedianDays(c.Requests.Select(r => r.ClinicDays), minimum),
                        MedianDays(c.Requests.Select(r => r.OverallDays), minimum)))
                    .OrderBy(c => SlaFigures.NotEnoughData(c.Completed, minimum)).ThenByDescending(c => c.Completed).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase),
            ]);
    }

    /// <param name="clinics">Null for users who may not compare clinics.</param>
    public static ReportCostView Cost(
        ReportPeriod period, IReadOnlyList<ReportEstimates> estimates, IReadOnlyList<NamedReference> purposes, IReadOnlyList<NamedReference>? clinics, int minimum)
    {
        var inPeriod = estimates.Where(e => period.Holds(e.Month)).ToList();
        return new(
            period.View(),
            inPeriod.Sum(e => e.Count),
            inPeriod.Where(e => e.Currency is null).Sum(e => e.Count),
            minimum,
            [.. estimates.Where(e => e.Currency is not null).GroupBy(e => e.Currency!).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => Currency(g.Key, [.. g]))]);

        ReportCurrencyView Currency(string currency, IReadOnlyList<ReportEstimates> all)
        {
            var now = all.Where(e => period.Holds(e.Month)).ToList();
            IReadOnlyList<ReportCostGroupView> By(IReadOnlyList<NamedReference> groups, Func<ReportEstimates, int?> of) =>
                [.. groups.Select(g => (Group: g, Estimates: now.Where(e => of(e) == g.Id).ToList())).Where(g => g.Estimates.Count > 0)
                    .Select(g => new ReportCostGroupView(g.Group.Id, g.Group.Name, Amounts(g.Estimates, minimum)))];
            return new(
                currency,
                Amounts(now, minimum),
                period.IncludesThisMonth ? null : Amounts([.. all.Where(e => period.PreviousHolds(e.Month))], minimum),
                [.. period.ChartMonths.Select(m => new ReportCostMonthView(ReportPeriod.Text(m), m == period.ThisMonth, period.Holds(m), Amounts([.. all.Where(e => e.Month == m)], minimum)))],
                By(purposes, e => e.PurposeId),
                clinics is null ? null : By(clinics, e => e.ClinicId));
        }
    }

    /// <summary>The middle value, or the mean of the two middle ones; null without any.</summary>
    public static decimal? Median(IEnumerable<decimal> values) => Median([.. values.Select(v => (v, 1))]);

    /// <summary>The same for values that each occur a number of times.</summary>
    private static decimal? Median(IReadOnlyList<(decimal Value, int Count)> values)
    {
        var total = values.Sum(v => v.Count);
        if (total == 0)
        {
            return null;
        }

        var sorted = values.OrderBy(v => v.Value).ToList();
        decimal At(int position)
        {
            foreach (var (value, count) in sorted)
            {
                if ((position -= count) < 0)
                {
                    return value;
                }
            }

            throw new ArgumentOutOfRangeException(nameof(position));
        }

        return (At((total - 1) / 2) + At(total / 2)) / 2m;
    }

    private static ReportOnTimeView OnTime(IEnumerable<ReportCompleted> completed, int minimum)
    {
        var results = completed.ToLookup(c => c.Sla);
        var (met, breached) = (results[RequestSlaResult.Met].Count(), results[RequestSlaResult.Breached].Count());
        return new(met, breached, SlaFigures.Percent(met, met + breached, minimum));
    }

    private static decimal? MedianDays(IEnumerable<decimal?> days, int minimum)
    {
        var known = days.OfType<decimal>().ToList();
        return SlaFigures.Average(Median(known), known.Count, minimum);
    }

    private static List<ReportStepView> StepViews(IReadOnlyList<ReportStepFigures> figures, int minimum)
    {
        // Compared before rounding, so a step that is a few minutes late isn't level with its target.
        var slowest = figures.Where(f => !SlaFigures.NotEnoughData(f.Requests, minimum) && f.MedianDays > f.TargetDays).MaxBy(f => f.MedianDays - f.TargetDays)?.Step;
        return
        [
            .. Steps.Select(s =>
            {
                var step = figures.FirstOrDefault(f => f.Step == s.Key) ?? new(s.Key, 0, 0, 0, 0, 0);
                return new ReportStepView(
                    s.Key,
                    s.Name,
                    step.Requests,
                    SlaFigures.Average(step.MedianDays, step.Requests, minimum),
                    SlaFigures.Average(step.TargetDays, step.Requests, minimum),
                    SlaFigures.Percent(step.OnTime, step.Known, minimum),
                    s.Key == slowest);
            }),
        ];
    }

    private static ReportAmountsView Amounts(IReadOnlyList<ReportEstimates> estimates, int minimum)
    {
        var requests = estimates.Sum(e => e.Count);
        var (company, crew) = (estimates.Sum(e => e.Company * e.Count), estimates.Sum(e => e.Crew * e.Count));
        return new(
            requests,
            MoneyRules.Text(company + crew),
            MoneyRules.Text(company),
            MoneyRules.Text(crew),
            SlaFigures.NotEnoughData(requests, minimum) ? null : MoneyRules.Text(Median([.. estimates.Select(e => (e.Company + e.Crew, e.Count))])!.Value));
    }
}
