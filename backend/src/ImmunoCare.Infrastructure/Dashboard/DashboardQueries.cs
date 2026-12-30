using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Dashboard;

/// <summary>
/// Calculates the dashboard from the tables, for the current client only (the DbContext's
/// query filters limit every query to it). Only active crew (and their records) count.
/// "Today" and the period use the client's own time zone; timestamps are stored in UTC.
/// </summary>
internal sealed class DashboardQueries(ImmunoCareDbContext db, ClientCalendars calendars, IDashboardReadiness readiness, IWorkforceQueries workforce)
    : IDashboardQueries
{
    public const int TrendMonths = 6;
    public const int AttentionRows = 5;
    public const int StaleRequestDays = 14;
    public const int TurnaroundWindowDays = 30;
    public const double ComplianceRiskThreshold = 95;

    public async Task<DashboardResponse> GetAsync(CancellationToken cancellationToken)
    {
        var calendar = await calendars.GetAsync(cancellationToken);
        var now = calendar.Now;
        var today = calendar.Today;
        var period = new DashboardPeriod(new DateOnly(today.Year, 1, 1), today);
        var periodStart = calendar.StartOfDayUtc(period.From);

        // Crew, readiness and compliance: from the medical records.
        var figures = await readiness.GetAsync(today, TrendMonths, cancellationToken);
        var available = await db.CrewMembers.AsNoTracking()
            .Where(c => c.IsActive && c.AvailableForDeployment).Select(c => c.Id).ToListAsync(cancellationToken);

        // Requests.
        // Drafts are not requests yet, and cancelled or rejected requests (not set by anything yet) have ended: they count nowhere.
        var requests = db.MedicalRequests.AsNoTracking()
            .Where(r => r.CrewMember.IsActive && r.Stage != MedicalRequestStage.Draft && r.Stage != MedicalRequestStage.Cancelled
                        && r.Stage != MedicalRequestStage.Rejected);
        var openByStage = await requests
            .Where(r => r.Stage != MedicalRequestStage.Completed)
            .GroupBy(r => r.Stage)
            .Select(g => new { Stage = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Stage, x => x.Count, cancellationToken);
        var completedInPeriod = await requests.CountAsync(
            r => r.Stage == MedicalRequestStage.Completed && r.CompletedAt >= periodStart, cancellationToken);

        var typeCounts = await requests
            .Where(r => r.RequestedAt >= periodStart)
            .GroupBy(r => r.Type)
            .Select(g => new { Type = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Type, x => x.Count, cancellationToken);

        var turnaround = await GetTurnaroundAsync(requests, now, cancellationToken);

        // Appointments and crew who need attention.
        var appointments = await GetTodaysAppointmentsAsync(requests, today, cancellationToken);
        var attention = await GetAttentionAsync(cancellationToken);

        // Insight inputs.
        var weekAgo = now.AddDays(-7);
        var twoWeeksAgo = now.AddDays(-14);
        var pemeThisWeek = await requests.CountAsync(
            r => r.Type == MedicalRequestType.Peme && r.CompletedAt >= weekAgo, cancellationToken);
        var pemeLastWeek = await requests.CountAsync(
            r => r.Type == MedicalRequestType.Peme && r.CompletedAt >= twoWeeksAgo && r.CompletedAt < weekAgo,
            cancellationToken);
        var staleBefore = now.AddDays(-StaleRequestDays);
        var staleOpenRequests = await requests.CountAsync(
            r => r.Stage != MedicalRequestStage.Completed && r.RequestedAt < staleBefore, cancellationToken);

        var summary = new DashboardSummary(
            TotalCrew: figures.TotalCrew,
            MedicallyReady: figures.ReadyCrew.Count,
            InProcess: figures.InProcess,
            ForAction: figures.ForAction,
            AppointmentsToday: appointments.Appointments.Sum(a => a.CrewCount),
            ReadyForDeployment: available.Count(figures.ReadyCrew.Contains),
            MedicalCompliancePercent: figures.CompliantPercent,
            MedicalComplianceChangePoints: figures.PreviousCompliantPercent is { } before ? DashboardMath.Round1(figures.CompliantPercent - before) : null,
            ReadinessTargetPercent: figures.TargetPercent);

        var pipeline = new RequestPipelineCounts(
            // "Requested" on the dashboard: submitted and not booked yet, whether or not it is approved.
            openByStage.GetValueOrDefault(MedicalRequestStage.PendingApproval) + openByStage.GetValueOrDefault(MedicalRequestStage.Approved),
            openByStage.GetValueOrDefault(MedicalRequestStage.Scheduled),
            openByStage.GetValueOrDefault(MedicalRequestStage.InProgress),
            openByStage.GetValueOrDefault(MedicalRequestStage.ForReview),
            completedInPeriod);

        // Request types: most frequent first, "Others" always last.
        var requestTypes = Enum.GetValues<MedicalRequestType>()
            .Select(type =>
            {
                var (key, label) = DashboardLabels.RequestType(type);
                return (Type: type, Item: new RequestTypeCount(key, label, typeCounts.GetValueOrDefault(type)));
            })
            .OrderBy(x => x.Type == MedicalRequestType.Other)
            .ThenByDescending(x => x.Item.Count)
            .Select(x => x.Item)
            .ToList();

        var insights = DashboardInsightRules.Build(new DashboardInsightInputs(
            figures.TotalCrew,
            figures.ReadyPercent,
            figures.PreviousReadyPercent,
            attention.TotalCount,
            WorkforceRules.JoiningSoonDays,
            pemeThisWeek,
            pemeLastWeek,
            staleOpenRequests,
            StaleRequestDays,
            figures.Certificates,
            ComplianceRiskThreshold));

        return new DashboardResponse(
            period, now, summary, pipeline, insights, appointments, attention, figures.Certificates, figures.Trend, turnaround, requestTypes);
    }

    /// <summary>Average request-to-clearance days for the last window and the window before it.</summary>
    private static async Task<TurnaroundSummary> GetTurnaroundAsync(
        IQueryable<MedicalRequest> requests, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var windowStart = now.AddDays(-TurnaroundWindowDays);
        var previousStart = now.AddDays(-2 * TurnaroundWindowDays);

        var completed = await requests
            .Where(r => r.CompletedAt >= previousStart)
            .Select(r => new { RequestedAt = r.RequestedAt!.Value, CompletedAt = r.CompletedAt!.Value })
            .ToListAsync(cancellationToken);

        double? AverageDays(Func<DateTimeOffset, bool> inWindow)
        {
            var days = completed.Where(r => inWindow(r.CompletedAt))
                .Select(r => (r.CompletedAt - r.RequestedAt).TotalDays)
                .ToList();
            return days.Count == 0 ? null : DashboardMath.Round1(days.Average());
        }

        return new TurnaroundSummary(
            AverageDays(at => at >= windowStart),
            AverageDays(at => at < windowStart),
            TurnaroundWindowDays);
    }

    /// <summary>
    /// Today's booked clinic visits, grouped by start time, clinic and type, earliest first: requests whose schedule the
    /// clinic confirmed, also after the crew member arrived. The date and time are the clinic's own, as on the request.
    /// </summary>
    private static async Task<AppointmentDay> GetTodaysAppointmentsAsync(
        IQueryable<MedicalRequest> requests, DateOnly today, CancellationToken cancellationToken)
    {
        // An approved request only proposes its slot; the clinic hasn't confirmed it yet.
        var rows = await requests
            .Where(r => r.AppointmentDate == today && r.AppointmentStartTime != null && r.ClinicId != null
                        && r.Stage != MedicalRequestStage.PendingApproval && r.Stage != MedicalRequestStage.Approved)
            .Select(r => new { Time = r.AppointmentStartTime!.Value, ClinicId = r.ClinicId!.Value, ClinicName = r.Clinic!.Name, r.Type })
            .ToListAsync(cancellationToken);

        var slots = rows
            .GroupBy(r => (r.Time, r.ClinicId, r.ClinicName, r.Type))
            .OrderBy(g => g.Key.Time)
            .ThenBy(g => g.Key.ClinicName, StringComparer.Ordinal)
            .ThenBy(g => g.Key.Type)
            .Select(g =>
            {
                var (key, label) = DashboardLabels.RequestType(g.Key.Type);
                return new AppointmentSlot(
                    $"{g.Key.Time:HHmm}-{g.Key.ClinicId}-{key}", g.Key.Time.ToString("HH:mm"), g.Count(), label, g.Key.ClinicName);
            })
            .ToList();

        return new AppointmentDay(today, slots);
    }

    /// <summary>Who joins soon and won't be ready, the soonest first.</summary>
    private async Task<CrewForAttention> GetAttentionAsync(CancellationToken cancellationToken)
    {
        var attention = await workforce.AttentionAsync(AttentionRows, cancellationToken);
        return new CrewForAttention(attention.Total, attention.Rows?
            .Select(r => new AttentionCrewItem(
                r.EmployeeNumber, r.Name, r.Joining!.Vessel.Name, r.Joining.Date, r.Joining.DaysToJoining, r.MainBlocker, r.Progress, r.CrewId))
            .ToList());
    }
}
