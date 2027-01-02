using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Reports;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Reports;

/// <summary>
/// The reports' totals (reports-analytics.md), added up by the database. EF queries, so the client filter scopes every table
/// to the session's company.
/// </summary>
internal sealed class ReportStore(ImmunoCareDbContext db) : IReportStore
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

    /// <summary>Submitted requests; drafts never count.</summary>
    private IQueryable<MedicalRequest> Requests(int? purposeId, int? clinicId) =>
        db.MedicalRequests.AsNoTracking()
            .Where(r => r.Stage != MedicalRequestStage.Draft && r.RequestedAt != null)
            .Where(r => purposeId == null || r.PurposeId == purposeId)
            .Where(r => clinicId == null || r.ClinicId == clinicId);
}
