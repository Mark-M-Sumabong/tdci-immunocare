using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Reports;

// Reports & Analytics (docs/architecture/reports-analytics.md): totals over months. Nothing here names a crew member or a
// request, or says how an examination ended.

/// <param name="From">The first month, as <c>YYYY-MM</c>; without both months, the last six full ones.</param>
/// <param name="Purpose">A purpose's id.</param>
/// <param name="Clinic">A clinic's id. It needs <c>medical-requests.view-sla-analytics</c>, or clinics could be compared by counting.</param>
public sealed record ReportInput(string? From = null, string? To = null, int? Purpose = null, int? Clinic = null);

/// <summary>The view, or what was wrong with the question, or the permission it lacks.</summary>
/// <param name="Used">The period and which filters were used, for the access log; never a filter's value.</param>
public sealed record ReportAnswer<T>(T? View, IReadOnlyDictionary<string, string[]>? Errors = null, string? MissingPermission = null, string? Used = null)
    where T : class;

/// <param name="PreviousFrom">The same number of months just before; left out with a period that includes this month, which isn't compared.</param>
public sealed record ReportPeriodView(
    string From,
    string To,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreviousFrom,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreviousTo);

public sealed record ReportCountsView(int Submitted, int Completed, int Rejected, int Cancelled);

/// <param name="SoFar">The running month.</param>
/// <param name="InPeriod">False for the running month shown after the last full one: the totals leave it out.</param>
public sealed record ReportVolumeMonthView(string Month, bool SoFar, bool InPeriod, ReportCountsView Counts);

public sealed record ReportVolumePurposeView(int PurposeId, string Name, ReportCountsView Counts);

/// <param name="OpenNow">Submitted and not ended, today: it doesn't follow the period.</param>
/// <param name="Previous">Left out when the period isn't compared.</param>
/// <param name="Purposes">Those with a request in the period.</param>
public sealed record ReportVolumeView(
    ReportPeriodView Period,
    ReportCountsView Totals,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReportCountsView? Previous,
    int OpenNow,
    IReadOnlyList<ReportVolumeMonthView> Months,
    IReadOnlyList<ReportVolumePurposeView> Purposes);

/// <param name="ReadyPercent">At the month's end, or today for the running one; left out before the first medical record.</param>
public sealed record ReportReadinessMonthView(string Month, bool SoFar, bool InPeriod, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ReadyPercent);

/// <param name="ReadyPercent">At the end of the period; left out before the first medical record.</param>
/// <param name="PreviousReadyPercent">At the end of the previous period; left out when there is none to compare with.</param>
public sealed record ReportReadinessView(
    ReportPeriodView Period,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ReadyPercent,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? PreviousReadyPercent,
    double TargetPercent,
    IReadOnlyList<ReportReadinessMonthView> Months);

/// <param name="Sections">The sections the user may open.</param>
/// <param name="Clinics">Left out for users who may not compare clinics.</param>
public sealed record ReportOptionsView(
    IReadOnlyList<string> Sections,
    IReadOnlyList<NamedReference> Purposes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<NamedReference>? Clinics,
    string ThisMonth,
    string EarliestMonth,
    int MaxMonths);

public static class ReportSections
{
    public const string Volume = "volume";
    public const string Readiness = "readiness";
}

/// <param name="Outcome">How the requests ended; null for submitted ones.</param>
public sealed record ReportVolumeCount(DateOnly Month, int PurposeId, RequestSlaOutcome? Outcome, int Count);

public interface IReportStore
{
    /// <summary>The company's purposes, inactive ones included: old requests keep theirs.</summary>
    Task<IReadOnlyList<NamedReference>> PurposesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<NamedReference>> ClinicsAsync(CancellationToken cancellationToken);

    /// <summary>Requests submitted and ended per month and purpose, both months included.</summary>
    Task<IReadOnlyList<ReportVolumeCount>> VolumeAsync(
        DateOnly from, DateOnly to, int? purposeId, int? clinicId, WorkingCalendar calendar, CancellationToken cancellationToken);

    Task<int> OpenAsync(int? purposeId, int? clinicId, CancellationToken cancellationToken);
}

public interface IReportQueries
{
    Task<ReportOptionsView> OptionsAsync(CancellationToken cancellationToken);

    Task<ReportAnswer<ReportVolumeView>> VolumeAsync(ReportInput input, CancellationToken cancellationToken);

    /// <summary>All of the company's active crew: purpose and clinic don't apply.</summary>
    Task<ReportAnswer<ReportReadinessView>> ReadinessAsync(string? from, string? to, CancellationToken cancellationToken);
}

public sealed class ReportQueryService(
    IReportStore store, IDashboardReadiness readiness, IWorkingCalendars calendars, ICurrentPermissions permissions, TimeProvider clock) : IReportQueries
{
    public async Task<ReportOptionsView> OptionsAsync(CancellationToken cancellationToken)
    {
        var thisMonth = ReportPeriod.MonthOf(Today(await calendars.GetAsync(cancellationToken)));
        return new(
            [ReportSections.Volume, ReportSections.Readiness],
            await store.PurposesAsync(cancellationToken),
            MayCompareClinics ? await store.ClinicsAsync(cancellationToken) : null,
            ReportPeriod.Text(thisMonth),
            ReportPeriod.Text(ReportPeriod.Earliest(thisMonth)),
            ReportPeriod.MaxMonths);
    }

    public async Task<ReportAnswer<ReportVolumeView>> VolumeAsync(ReportInput input, CancellationToken cancellationToken)
    {
        if (input.Clinic is not null && !MayCompareClinics)
        {
            return new(null, MissingPermission: Permissions.MedicalRequestsViewSlaAnalytics);
        }

        var errors = new FieldErrors();
        var calendar = await calendars.GetAsync(cancellationToken);
        var period = ReportPeriod.Create(input.From, input.To, Today(calendar), errors);
        var purposes = await store.PurposesAsync(cancellationToken);
        if (input.Purpose is { } purpose && purposes.All(p => p.Id != purpose))
        {
            errors.Add("purpose", "This purpose isn't known.");
        }

        if (input.Clinic is { } clinic && (await store.ClinicsAsync(cancellationToken)).All(c => c.Id != clinic))
        {
            errors.Add("clinic", "This clinic isn't known.");
        }

        if (period is null || !errors.IsEmpty)
        {
            return new(null, errors.ToDictionary());
        }

        var counts = await store.VolumeAsync(
            period.IncludesThisMonth ? period.From : period.PreviousFrom, period.ChartMonths[^1], input.Purpose, input.Clinic, calendar, cancellationToken);
        var open = await store.OpenAsync(input.Purpose, input.Clinic, cancellationToken);
        return new(Volume(period, counts, open, purposes), Used: Used(period, input));
    }

    public async Task<ReportAnswer<ReportReadinessView>> ReadinessAsync(string? from, string? to, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var today = Today(await calendars.GetAsync(cancellationToken));
        if (ReportPeriod.Create(from, to, today, errors) is not { } period)
        {
            return new(null, errors.ToDictionary());
        }

        // The dashboard's own trend, so the two can't disagree. It counts back from this month, up to the end of the previous period.
        var months = ReportPeriod.MonthsBetween(period.PreviousTo, period.ThisMonth) + 1;
        var figures = await readiness.GetAsync(today, months, cancellationToken);
        return new(Readiness(period, figures.Trend, figures.TargetPercent), Used: Used(period));
    }

    public static ReportVolumeView Volume(ReportPeriod period, IReadOnlyList<ReportVolumeCount> counts, int openNow, IReadOnlyList<NamedReference> purposes)
    {
        bool InPeriod(DateOnly month) => month >= period.From && month <= period.To;
        var inPeriod = counts.Where(c => InPeriod(c.Month)).ToList();
        return new(
            View(period),
            Sum(inPeriod),
            period.IncludesThisMonth ? null : Sum(counts.Where(c => c.Month >= period.PreviousFrom && c.Month <= period.PreviousTo)),
            openNow,
            [.. period.ChartMonths.Select(m => new ReportVolumeMonthView(ReportPeriod.Text(m), m == period.ThisMonth, InPeriod(m), Sum(counts.Where(c => c.Month == m))))],
            [.. purposes.Select(p => (Purpose: p, Counts: inPeriod.Where(c => c.PurposeId == p.Id).ToList())).Where(p => p.Counts.Count > 0)
                .Select(p => new ReportVolumePurposeView(p.Purpose.Id, p.Purpose.Name, Sum(p.Counts)))]);
    }

    public static ReportReadinessView Readiness(ReportPeriod period, IReadOnlyList<ReadinessTrendPoint> trend, double target)
    {
        var byMonth = trend.ToDictionary(t => t.Month, t => t.ReadyPercent, StringComparer.Ordinal);
        double? At(DateOnly month) => byMonth.TryGetValue(ReportPeriod.Text(month), out var percent) ? percent : null;
        return new(
            View(period),
            At(period.To),
            period.IncludesThisMonth ? null : At(period.PreviousTo),
            target,
            [.. period.ChartMonths.Select(m => new ReportReadinessMonthView(ReportPeriod.Text(m), m == period.ThisMonth, m <= period.To, At(m)))]);
    }

    private bool MayCompareClinics => permissions.Has(Permissions.MedicalRequestsViewSlaAnalytics);

    private DateOnly Today(WorkingCalendar calendar) => calendar.DateOf(clock.GetUtcNow());

    private static ReportCountsView Sum(IEnumerable<ReportVolumeCount> counts)
    {
        var byOutcome = counts.ToLookup(c => c.Outcome, c => c.Count);
        return new(
            byOutcome[null].Sum(), byOutcome[RequestSlaOutcome.Completed].Sum(), byOutcome[RequestSlaOutcome.Rejected].Sum(), byOutcome[RequestSlaOutcome.Cancelled].Sum());
    }

    private static ReportPeriodView View(ReportPeriod period) => new(
        ReportPeriod.Text(period.From),
        ReportPeriod.Text(period.To),
        period.IncludesThisMonth ? null : ReportPeriod.Text(period.PreviousFrom),
        period.IncludesThisMonth ? null : ReportPeriod.Text(period.PreviousTo));

    private static string Used(ReportPeriod period, ReportInput? input = null) => string.Create(
        CultureInfo.InvariantCulture,
        $"{ReportPeriod.Text(period.From)} to {ReportPeriod.Text(period.To)}{(input?.Purpose is null ? "" : ", one purpose")}{(input?.Clinic is null ? "" : ", one clinic")}");
}
