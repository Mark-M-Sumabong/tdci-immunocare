using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Workforce;

namespace ImmunoCare.Application.Dashboard;

/// <summary>
/// The dashboard's readiness and compliance from the medical records (workforce-readiness.md, W-2), by the rules of Workforce
/// Readiness and the records hub, so the three pages can't disagree.
/// </summary>
/// <param name="ReadyCrew">Ready today, with or without restrictions.</param>
/// <param name="InProcess">Not ready, with an open medical request.</param>
/// <param name="ForAction">Not ready, without one.</param>
/// <param name="PreviousReadyPercent">At the end of last month; null when nobody had a record yet.</param>
/// <param name="CompliantPercent">Compliant crew, as in the records hub.</param>
/// <param name="Certificates">Per type that someone needs: the share of them with a valid one.</param>
/// <param name="Trend">Month-ends since there are records, then this month so far.</param>
public sealed record DashboardReadinessFigures(
    int TotalCrew,
    IReadOnlySet<int> ReadyCrew,
    int InProcess,
    int ForAction,
    double ReadyPercent,
    double? PreviousReadyPercent,
    double CompliantPercent,
    double? PreviousCompliantPercent,
    IReadOnlyList<ComplianceRate> Certificates,
    IReadOnlyList<ReadinessTrendPoint> Trend,
    int TargetPercent);

public interface IDashboardReadiness
{
    /// <param name="months">How many months the trend covers at most, this one included.</param>
    Task<DashboardReadinessFigures> GetAsync(DateOnly today, int months, CancellationToken cancellationToken);
}

public sealed class DashboardReadiness(IWorkforceStore workforce, ICrewRecordStore records, IWorkingCalendars calendars, ICurrentClient currentClient) : IDashboardReadiness
{
    public async Task<DashboardReadinessFigures> GetAsync(DateOnly today, int months, CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("The dashboard's readiness needs a client.");
        var data = await workforce.LoadAsync(clientId, null, cancellationToken);
        var timeline = new CrewRecordTimeline(await records.TimelineAsync(cancellationToken), await calendars.GetAsync(cancellationToken));
        return Build(data, timeline, today, months);
    }

    /// <summary>Earlier months use today's crew and requirements, like the hub's trends: earlier ones aren't kept.</summary>
    public static DashboardReadinessFigures Build(WorkforceData data, CrewRecordTimeline timeline, DateOnly today, int months)
    {
        var people = data.Crew.Select(c => WorkforcePerson.Of(c, data.MarginDays, today)).ToList();
        var ready = people.Where(p => WorkforceRules.IsReady(p.Readiness)).Select(p => p.Row.CrewId).ToHashSet();
        var inProcess = people.Count(p => !ready.Contains(p.Row.CrewId) && data.Requests.Contains(p.Row.CrewId));
        double Percent(int count) => DashboardMath.Percent(count, people.Count);

        // Before the first record every month would read 0%, as if everyone had been unfit.
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var earlier = Enumerable.Range(1, months - 1).Reverse()
            .Select(back => thisMonth.AddMonths(-back))
            .Select(month => (Month: month, Figures: timeline.On(month.AddMonths(1).AddDays(-1))))
            .SkipWhile(m => m.Figures.WithRecord == 0)
            .ToList();
        var last = earlier.Count == 0 ? null : earlier[^1].Figures;
        ReadinessTrendPoint Point(DateOnly month, int count) => new(month.ToString("yyyy-MM"), Percent(count), data.TargetPercent);

        return new DashboardReadinessFigures(
            people.Count,
            ready,
            inProcess,
            people.Count - ready.Count - inProcess,
            Percent(ready.Count),
            last is null ? null : Percent(last.Ready),
            Percent(timeline.On(today).Compliant),
            last is null ? null : Percent(last.Compliant),
            [.. timeline.TypesOn(today).Where(t => t.Needed > 0)
                .Select(t => new ComplianceRate(t.Type.Code.ToLowerInvariant().Replace('_', '-'), t.Type.Name, DashboardMath.Percent(t.Valid, t.Needed)))],
            [.. earlier.Select(m => Point(m.Month, m.Figures.Ready)), Point(thisMonth, ready.Count)],
            data.TargetPercent);
    }
}
