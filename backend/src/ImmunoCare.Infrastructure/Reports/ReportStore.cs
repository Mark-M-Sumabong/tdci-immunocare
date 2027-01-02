using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Reports;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Reports;

/// <summary>
/// The reports' totals (reports-analytics.md), added up by the database. EF queries, so the client filter scopes every table
/// to the session's company; the one in SQL names it.
/// </summary>
internal sealed class ReportStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IReportStore
{
    public async Task<IReadOnlyList<NamedReference>> PurposesAsync(CancellationToken cancellationToken) =>
        await db.MedicalRequestPurposes.AsNoTracking()
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => new NamedReference(p.Id, p.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<NamedReference>> ClinicsAsync(CancellationToken cancellationToken) =>
        await db.Clinics.AsNoTracking()
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new NamedReference(c.Id, c.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReportVolumeCount>> VolumeAsync(
        DateOnly from, DateOnly to, int? purposeId, int? clinicId, WorkingCalendar calendar, CancellationToken cancellationToken)
    {
        var (start, end, zone) = (calendar.StartOf(from).ToUniversalTime(), calendar.StartOf(to.AddMonths(1)).ToUniversalTime(), calendar.Zone.Id);
        var submitted = await Requests(purposeId, clinicId)
            .Where(r => r.RequestedAt >= start && r.RequestedAt < end)
            .Select(r => new { r.PurposeId, At = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(r.RequestedAt!.Value.UtcDateTime, zone) })
            .GroupBy(r => new { r.At.Year, r.At.Month, r.PurposeId })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.PurposeId, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var ended = await db.MedicalRequestSlaOutcomes.AsNoTracking()
            .Where(o => o.EndedMonth >= from && o.EndedMonth <= to)
            .Where(o => purposeId == null || o.PurposeId == purposeId)
            .Where(o => clinicId == null || o.ClinicId == clinicId)
            .GroupBy(o => new { o.EndedMonth, o.PurposeId, o.Outcome })
            .Select(g => new { g.Key.EndedMonth, g.Key.PurposeId, g.Key.Outcome, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return
        [
            .. submitted.Select(s => new ReportVolumeCount(new DateOnly(s.Year, s.Month, 1), s.PurposeId, null, s.Count)),
            .. ended.Select(e => new ReportVolumeCount(e.EndedMonth, e.PurposeId, e.Outcome, e.Count)),
        ];
    }

    public Task<int> OpenAsync(int? purposeId, int? clinicId, CancellationToken cancellationToken) =>
        Requests(purposeId, clinicId).CountAsync(
            r => r.Stage != MedicalRequestStage.Completed && r.Stage != MedicalRequestStage.Rejected && r.Stage != MedicalRequestStage.Cancelled, cancellationToken);

    public async Task<IReadOnlyList<ReportCompleted>> CompletedAsync(DateOnly from, DateOnly to, int? purposeId, int? clinicId, CancellationToken cancellationToken) =>
        await Completed(from, to, purposeId, clinicId)
            .Select(o => new ReportCompleted(o.EndedMonth, o.ClinicId, o.SlaResult, o.OverallDays, o.ClinicDays))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReportStepFigures>> StepsAsync(DateOnly from, DateOnly to, int? purposeId, int? clinicId, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return [];
        }

        // SQL, because EF has no median, and there are six rows per request. It doesn't get the client filter, so it names the client.
        // percentile_cont answers in floating point; the days have four decimals, so six bring back the exact value.
        return await db.Database.SqlQuery<ReportStepFigures>($"""
            SELECT "StepKey" AS "Step", count(*)::int AS "Requests",
                round((percentile_cont(0.5) WITHIN GROUP (ORDER BY "Days"))::numeric, 6) AS "MedianDays",
                round((percentile_cont(0.5) WITHIN GROUP (ORDER BY "TargetDays"))::numeric, 6) AS "TargetDays",
                count("OnTime")::int AS "Known", (count(*) FILTER (WHERE "OnTime"))::int AS "OnTime"
            FROM "MedicalRequestStepDurations"
            WHERE "ClientId" = {clientId} AND "EndedMonth" BETWEEN {from} AND {to}
                AND ({purposeId}::int IS NULL OR "PurposeId" = {purposeId}) AND ({clinicId}::int IS NULL OR "ClinicId" = {clinicId})
            GROUP BY "StepKey"
            """).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ReportEstimates>> EstimatesAsync(DateOnly from, DateOnly to, int? purposeId, int? clinicId, CancellationToken cancellationToken)
    {
        // Counted per amount: a price list gives many requests the same one.
        var rows = await Completed(from, to, purposeId, clinicId)
            .LeftJoin(
                db.MedicalRequestCostEstimates.AsNoTracking().Where(e => e.IsCurrent && e.UnpricedCount == 0 && e.ClinicId != null),
                o => o.MedicalRequestId,
                e => e.MedicalRequestId,
                (o, e) => new { o.EndedMonth, o.PurposeId, o.ClinicId, Currency = e == null ? null : e.Currency, Company = e == null ? 0 : e.CompanyTotal, Crew = e == null ? 0 : e.CrewTotal })
            .GroupBy(r => r)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new ReportEstimates(r.Key.EndedMonth, r.Key.PurposeId, r.Key.ClinicId, r.Key.Currency, r.Key.Company, r.Key.Crew, r.Count))];
    }

    public async Task<int> MinimumRequestsAsync(CancellationToken cancellationToken) =>
        await db.ClientSlaSettings.AsNoTracking().Select(s => (int?)s.MinimumSampleSize).FirstOrDefaultAsync(cancellationToken)
            ?? SlaPerformanceSettings.Default.MinimumSampleSize;

    private IQueryable<MedicalRequestSlaOutcome> Completed(DateOnly from, DateOnly to, int? purposeId, int? clinicId) =>
        db.MedicalRequestSlaOutcomes.AsNoTracking()
            .Where(o => o.Outcome == RequestSlaOutcome.Completed && o.EndedMonth >= from && o.EndedMonth <= to)
            .Where(o => purposeId == null || o.PurposeId == purposeId)
            .Where(o => clinicId == null || o.ClinicId == clinicId);

    /// <summary>Submitted requests; drafts never count.</summary>
    private IQueryable<MedicalRequest> Requests(int? purposeId, int? clinicId) =>
        db.MedicalRequests.AsNoTracking()
            .Where(r => r.Stage != MedicalRequestStage.Draft && r.RequestedAt != null)
            .Where(r => purposeId == null || r.PurposeId == purposeId)
            .Where(r => clinicId == null || r.ClinicId == clinicId);
}
