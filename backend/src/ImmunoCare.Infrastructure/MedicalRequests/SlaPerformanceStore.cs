using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Writes an ended request's SLA outcome and step durations (medical-request-sla-tab.md, S5, C1). The rows are built
/// by <see cref="SlaOutcomeBuilder"/>, the same calculation as the tab. Reads name the client explicitly, so they work
/// inside an action (with a current client) and in the start-up backfill (without one).
/// </summary>
internal static class SlaOutcomes
{
    /// <summary>
    /// Inside the action's transaction, after its save: the outcome of the request that just ended. A failure throws, so
    /// the action is never committed without it.
    /// </summary>
    public static async Task WriteAsync(ImmunoCareDbContext db, MedicalRequest request, DateTimeOffset endedAt, CancellationToken cancellationToken)
    {
        var facts = (await FactsAsync(db, request.ClientId, [request.Id], cancellationToken)).Single();
        var calendar = await CalendarAsync(db, request.ClientId, cancellationToken);
        var record = SlaOutcomeBuilder.Build(facts, calendar, endedAt)
            ?? throw new InvalidOperationException($"Request {request.Id} hasn't ended, so it has no SLA outcome.");
        Add(db, request.ClientId, record, backfilled: false);
        await db.SaveChangesAsync(cancellationToken);
    }

    public static async Task<IReadOnlyList<SlaOutcomeFacts>> FactsAsync(
        ImmunoCareDbContext db, int clientId, IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken)
    {
        var ids = requestIds.Distinct().ToList();
        var requests = await db.MedicalRequests.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.ClientId == clientId && ids.Contains(r.Id))
            .Select(r => new
            {
                r.Id,
                r.PurposeId,
                r.ClinicId,
                r.Stage,
                r.RequestedAt,
                r.CreatedAt,
                r.CompletedAt,
                r.ResultsRecordedAt,
                Target = db.MedicalRequestPurposes.IgnoreQueryFilters()
                    .Where(p => p.ClientId == r.ClientId && p.Id == r.PurposeId).Select(p => p.SlaTargetWorkingDays).FirstOrDefault(),
                Steps = db.MedicalRequestProcessSnapshots.IgnoreQueryFilters()
                    .Where(s => s.ClientId == r.ClientId && s.MedicalRequestId == r.Id).Select(s => s.Steps).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var history = await db.MedicalRequestStatusHistory.IgnoreQueryFilters().AsNoTracking()
            .Where(h => h.ClientId == clientId && ids.Contains(h.MedicalRequestId))
            .Select(h => new { h.MedicalRequestId, h.FromStatus, h.ToStatus, h.ChangedAt, h.ChangedBy })
            .ToListAsync(cancellationToken);
        var byRequest = history.ToLookup(h => h.MedicalRequestId);

        return requests.Select(r => new SlaOutcomeFacts(
                r.Id,
                r.PurposeId,
                r.ClinicId,
                r.Stage,
                r.RequestedAt,
                r.CreatedAt,
                r.CompletedAt,
                r.ResultsRecordedAt,
                r.Target,
                // The notes are never read: the outcome needs only who, what and when.
                byRequest[r.Id].Select(h => new StatusChangeView(h.FromStatus, h.ToStatus, h.ChangedAt, h.ChangedBy, null)).ToList(),
                ProcessSnapshotJson.Read(r.Steps)))
            .ToList();
    }

    /// <summary>The client's working calendar (as <c>WorkingCalendars</c>, for a named client).</summary>
    public static async Task<WorkingCalendar> CalendarAsync(ImmunoCareDbContext db, int clientId, CancellationToken cancellationToken)
    {
        var timeZoneId = await db.Clients.AsNoTracking().Where(c => c.Id == clientId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        var holidays = await db.ClientHolidays.IgnoreQueryFilters().AsNoTracking()
            .Where(h => h.ClientId == clientId).Select(h => h.Date).ToListAsync(cancellationToken);
        return new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById(timeZoneId), holidays);
    }

    public static void Add(ImmunoCareDbContext db, int clientId, SlaOutcomeRecord record, bool backfilled)
    {
        db.MedicalRequestSlaOutcomes.Add(new MedicalRequestSlaOutcome
        {
            ClientId = clientId,
            MedicalRequestId = record.RequestId,
            PurposeId = record.PurposeId,
            ClinicId = record.ClinicId,
            Outcome = record.Outcome,
            EndedAt = record.EndedAt.ToUniversalTime(),
            EndedMonth = record.EndedMonth,
            SlaResult = record.SlaStatus switch
            {
                SlaStatus.Met => RequestSlaResult.Met,
                SlaStatus.Breached => RequestSlaResult.Breached,
                _ => null,
            },
            TargetWorkingDays = record.TargetWorkingDays,
            SlaDays = record.SlaDays,
            ApprovalDays = record.ApprovalDays,
            ClinicDays = record.ClinicDays,
            OverallDays = record.OverallDays,
            Backfilled = backfilled,
        });
        db.MedicalRequestStepDurations.AddRange(record.Steps.Select(s => new MedicalRequestStepDuration
        {
            ClientId = clientId,
            MedicalRequestId = record.RequestId,
            PurposeId = record.PurposeId,
            ClinicId = record.ClinicId,
            StepKey = s.StepKey,
            StepNumber = s.Number,
            Days = s.Days,
            TargetDays = s.TargetDays,
            OnTime = s.Timeliness switch
            {
                StepTimeliness.OnTime => true,
                StepTimeliness.Late => false,
                _ => null,
            },
            EndedMonth = record.EndedMonth,
        }));
    }
}

/// <summary>
/// Gives every ended request without an SLA outcome its rows (C2), marked as backfilled. Runs at start-up, after the
/// migrations, without a current client; only adds what is missing, so running it again changes nothing.
/// </summary>
internal sealed class SlaOutcomeBackfill(ImmunoCareDbContext db, ILogger<SlaOutcomeBackfill> logger) : ISlaOutcomeBackfill
{
    private const int BatchSize = 200;

    private static readonly MedicalRequestStage[] Ended = [MedicalRequestStage.Completed, MedicalRequestStage.Rejected, MedicalRequestStage.Cancelled];

    public async Task<SlaBackfillResult> RunAsync(CancellationToken cancellationToken)
    {
        var added = 0;
        var skipped = 0;
        var clientIds = await db.Clients.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(cancellationToken);
        foreach (var clientId in clientIds)
        {
            var missing = await db.MedicalRequests.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.ClientId == clientId && Ended.Contains(r.Stage))
                .Where(r => !db.MedicalRequestSlaOutcomes.IgnoreQueryFilters().Any(o => o.ClientId == r.ClientId && o.MedicalRequestId == r.Id))
                .OrderBy(r => r.Id)
                .Select(r => r.Id)
                .ToListAsync(cancellationToken);
            if (missing.Count == 0)
            {
                continue;
            }

            var calendar = await SlaOutcomes.CalendarAsync(db, clientId, cancellationToken);
            foreach (var batch in missing.Chunk(BatchSize))
            {
                foreach (var facts in await SlaOutcomes.FactsAsync(db, clientId, batch, cancellationToken))
                {
                    // Without a known end (no completion time and no history entry for it) there's no month to count it in.
                    if (SlaOutcomeBuilder.EndedAt(facts) is not { } endedAt || SlaOutcomeBuilder.Build(facts, calendar, endedAt) is not { } record)
                    {
                        skipped++;
                        continue;
                    }

                    SlaOutcomes.Add(db, clientId, record, backfilled: true);
                    added++;
                }

                await db.SaveChangesAsync(cancellationToken);
                db.ChangeTracker.Clear();
            }
        }

        if (added > 0 || skipped > 0)
        {
            // Counts only: never a request, crew member or client name.
            logger.LogInformation("SLA outcomes backfilled: {Added} added, {Skipped} without a known end.", added, skipped);
        }

        return new SlaBackfillResult(added, skipped);
    }
}

/// <summary>
/// The SLA tab's company figures (S5, S9). EF queries, so the <c>ClientId</c> query filter keeps every read to the
/// session's client. Completed requests only, except where a count says otherwise; aggregates only.
/// </summary>
internal sealed class SlaPerformanceStore(ImmunoCareDbContext db) : ISlaPerformanceStore
{
    public async Task<SlaPerformanceSettings> SettingsAsync(CancellationToken cancellationToken)
    {
        var row = await db.ClientSlaSettings.AsNoTracking()
            .Select(s => new SlaPerformanceSettings(s.RiskSlackDays, s.MedianMinimumSamples, s.MinimumSampleSize, s.NeedsBusinessReview))
            .FirstOrDefaultAsync(cancellationToken);
        return row ?? SlaPerformanceSettings.Default;
    }

    public async Task<IReadOnlyList<StepMedian>> StepMediansAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken)
    {
        // A few rows per completed request: the medians are worked out here, exactly.
        var rows = await db.MedicalRequestStepDurations.AsNoTracking()
            .Where(d => d.PurposeId == purposeId && d.EndedMonth >= fromMonth && d.EndedMonth <= toMonth)
            .Select(d => new { d.StepKey, d.Days })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.StepKey)
            .Select(g => new StepMedian(g.Key, Median(g.Select(r => r.Days).ToList()), g.Count()))
            .OrderBy(m => m.StepKey, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<MonthCompliance>> MonthlyComplianceAsync(
        int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
        await Completed(purposeId, fromMonth, toMonth)
            .GroupBy(o => o.EndedMonth)
            .OrderBy(g => g.Key)
            .Select(g => new MonthCompliance(g.Key, g.Count(o => o.SlaResult != null), g.Count(o => o.SlaResult == RequestSlaResult.Met)))
            .ToListAsync(cancellationToken);

    public async Task<PeriodTotals> TotalsAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken)
    {
        var rows = Completed(purposeId, fromMonth, toMonth).Where(o => o.SlaResult != null);
        var met = await rows.CountAsync(o => o.SlaResult == RequestSlaResult.Met, cancellationToken);
        var breached = await rows.CountAsync(o => o.SlaResult == RequestSlaResult.Breached, cancellationToken);
        var average = await rows.AverageAsync(o => o.SlaDays, cancellationToken);
        return new PeriodTotals(met + breached, met, breached, average);
    }

    public Task<AverageFigure> ClinicAverageAsync(int clinicId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
        AverageAsync(
            db.MedicalRequestSlaOutcomes.AsNoTracking()
                .Where(o => o.Outcome == RequestSlaOutcome.Completed && o.ClinicId == clinicId && o.EndedMonth >= fromMonth && o.EndedMonth <= toMonth)
                .Select(o => o.ClinicDays),
            cancellationToken);

    public Task<AverageFigure> ApprovalAverageAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
        AverageAsync(
            db.MedicalRequestSlaOutcomes.AsNoTracking()
                .Where(o => o.Outcome == RequestSlaOutcome.Completed && o.EndedMonth >= fromMonth && o.EndedMonth <= toMonth)
                .Select(o => o.ApprovalDays),
            cancellationToken);

    public Task<AverageFigure> OverallCycleAverageAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
        AverageAsync(Completed(purposeId, fromMonth, toMonth).Select(o => o.OverallDays), cancellationToken);

    /// <summary>The middle value, or the mean of the two middle ones.</summary>
    public static decimal Median(IReadOnlyList<decimal> values)
    {
        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2m;
    }

    private IQueryable<MedicalRequestSlaOutcome> Completed(int purposeId, DateOnly fromMonth, DateOnly toMonth) =>
        db.MedicalRequestSlaOutcomes.AsNoTracking()
            .Where(o => o.Outcome == RequestSlaOutcome.Completed && o.PurposeId == purposeId && o.EndedMonth >= fromMonth && o.EndedMonth <= toMonth);

    private static async Task<AverageFigure> AverageAsync(IQueryable<decimal?> values, CancellationToken cancellationToken)
    {
        var known = values.Where(v => v != null);
        var sample = await known.CountAsync(cancellationToken);
        return new AverageFigure(sample == 0 ? null : await known.AverageAsync(cancellationToken), sample);
    }
}
