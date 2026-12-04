using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Domain.Crew;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Dashboard;

/// <summary>
/// Calculates the dashboard from the tables, for the current client only (the DbContext's
/// query filters limit every query to it). Only active crew (and their records) count.
/// "Today" and the period use the client's own time zone; timestamps are stored in UTC.
/// </summary>
internal sealed class DashboardQueries(ImmunoCareDbContext db, TimeProvider clock, ICurrentClient currentClient)
    : IDashboardQueries
{
    public const int TrendMonths = 6;
    public const int CaseRows = 5;
    public const int ActionWindowDays = 7;
    public const int StaleRequestDays = 14;
    public const int TurnaroundWindowDays = 30;
    public const double ComplianceRiskThreshold = 95;
    public const double DefaultReadinessTarget = 95;

    public async Task<DashboardResponse> GetAsync(CancellationToken cancellationToken)
    {
        var calendar = await GetClientCalendarAsync(cancellationToken);
        var now = calendar.Now;
        var today = calendar.Today;
        var period = new DashboardPeriod(new DateOnly(today.Year, 1, 1), today);
        var periodStart = calendar.StartOfDayUtc(period.From);
        var thisMonth = new DateOnly(today.Year, today.Month, 1);

        // Crew and readiness.
        var crew = db.CrewMembers.AsNoTracking().Where(c => c.IsActive);
        var byReadiness = await crew
            .GroupBy(c => c.Readiness)
            .Select(g => new { Readiness = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Readiness, x => x.Count, cancellationToken);
        var totalCrew = byReadiness.Values.Sum();
        var ready = byReadiness.GetValueOrDefault(MedicalReadiness.Ready);
        var readyForDeployment = await crew.CountAsync(
            c => c.Readiness == MedicalReadiness.Ready && c.AvailableForDeployment, cancellationToken);

        // Month-end history: the latest snapshots before this month, oldest first.
        var snapshots = await db.ReadinessSnapshots.AsNoTracking()
            .Where(s => s.Month < thisMonth)
            .OrderByDescending(s => s.Month)
            .Take(TrendMonths - 1)
            .ToListAsync(cancellationToken);
        snapshots.Reverse();
        var lastMonth = snapshots.LastOrDefault();
        var target = lastMonth is null ? DefaultReadinessTarget : (double)lastMonth.TargetPercent;

        // Compliance: share of active crew holding a valid certificate of each type today.
        var validCrewByType = await db.MedicalCertificates.AsNoTracking()
            .Where(c => c.CrewMember.IsActive && c.IssuedOn <= today && c.ExpiresOn >= today)
            .GroupBy(c => c.Type)
            .Select(g => new { Type = g.Key, Crew = g.Select(c => c.CrewMemberId).Distinct().Count() })
            .ToDictionaryAsync(x => x.Type, x => x.Crew, cancellationToken);
        var compliance = Enum.GetValues<CertificateType>().Select(type =>
        {
            var (key, label) = DashboardLabels.Compliance(type);
            return new ComplianceRate(key, label, DashboardMath.Percent(validCrewByType.GetValueOrDefault(type), totalCrew));
        }).ToList();
        var overallCompliance = DashboardMath.Percent(
            validCrewByType.Values.Sum(), totalCrew * Enum.GetValues<CertificateType>().Length);

        // Requests.
        var requests = db.MedicalRequests.AsNoTracking().Where(r => r.CrewMember.IsActive);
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

        // Appointments and cases.
        var appointments = await GetTodaysAppointmentsAsync(calendar, cancellationToken);
        var cases = await GetCasesAsync(cancellationToken);

        // Insight inputs.
        var actionDeadline = today.AddDays(ActionWindowDays);
        var crewNeedingActionSoon = await db.MedicalCases.AsNoTracking()
            .Where(c => c.ResolvedAt == null && c.CrewMember.IsActive && c.DueDate <= actionDeadline)
            .Select(c => c.CrewMemberId)
            .Distinct()
            .CountAsync(cancellationToken);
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

        var readyPercent = DashboardMath.Percent(ready, totalCrew);
        double? lastMonthReadyPercent = lastMonth is null
            ? null
            : DashboardMath.Percent(lastMonth.MedicallyReady, lastMonth.TotalCrew);

        var summary = new DashboardSummary(
            TotalCrew: totalCrew,
            TotalCrewChangePercent: DashboardMath.ChangePercent(totalCrew, lastMonth?.TotalCrew),
            MedicallyReady: ready,
            InProcess: byReadiness.GetValueOrDefault(MedicalReadiness.InProcess),
            ForAction: byReadiness.GetValueOrDefault(MedicalReadiness.ForAction),
            AppointmentsToday: appointments.Appointments.Sum(a => a.CrewCount),
            ReadyForDeployment: readyForDeployment,
            MedicalCompliancePercent: overallCompliance,
            MedicalComplianceChangePoints: lastMonth is null
                ? null
                : DashboardMath.Round1(overallCompliance - (double)lastMonth.CompliancePercent),
            ReadinessTargetPercent: target);

        var pipeline = new RequestPipelineCounts(
            openByStage.GetValueOrDefault(MedicalRequestStage.Requested),
            openByStage.GetValueOrDefault(MedicalRequestStage.Scheduled),
            openByStage.GetValueOrDefault(MedicalRequestStage.InProgress),
            openByStage.GetValueOrDefault(MedicalRequestStage.ForReview),
            completedInPeriod);

        // Trend: month-end snapshots, then this month so far (the same figure as the readiness donut).
        var trend = snapshots
            .Select(s => new ReadinessTrendPoint(
                s.Month.ToString("yyyy-MM"),
                DashboardMath.Percent(s.MedicallyReady, s.TotalCrew),
                (double)s.TargetPercent))
            .Append(new ReadinessTrendPoint(thisMonth.ToString("yyyy-MM"), readyPercent, target))
            .ToList();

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
            totalCrew,
            readyPercent,
            lastMonthReadyPercent,
            crewNeedingActionSoon,
            ActionWindowDays,
            pemeThisWeek,
            pemeLastWeek,
            staleOpenRequests,
            StaleRequestDays,
            compliance,
            ComplianceRiskThreshold));

        return new DashboardResponse(
            period, now, summary, pipeline, insights, appointments, cases, compliance, trend, turnaround, requestTypes);
    }

    /// <summary>Average request-to-clearance days for the last window and the window before it.</summary>
    private static async Task<TurnaroundSummary> GetTurnaroundAsync(
        IQueryable<MedicalRequest> requests, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var windowStart = now.AddDays(-TurnaroundWindowDays);
        var previousStart = now.AddDays(-2 * TurnaroundWindowDays);

        var completed = await requests
            .Where(r => r.CompletedAt >= previousStart)
            .Select(r => new { r.RequestedAt, CompletedAt = r.CompletedAt!.Value })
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

    /// <summary>Today's appointments grouped by start time, clinic and type, earliest first.</summary>
    private async Task<AppointmentDay> GetTodaysAppointmentsAsync(ClientCalendar calendar, CancellationToken cancellationToken)
    {
        var today = calendar.Today;
        var start = calendar.StartOfDayUtc(today);
        var end = calendar.StartOfDayUtc(today.AddDays(1));

        var rows = await db.Appointments.AsNoTracking()
            .Where(a => a.CrewMember.IsActive && a.ScheduledAt >= start && a.ScheduledAt < end)
            .Select(a => new { a.ScheduledAt, a.ClinicId, ClinicName = a.Clinic.Name, a.Type })
            .ToListAsync(cancellationToken);

        var slots = rows
            .Select(a => new { Time = calendar.LocalTimeOf(a.ScheduledAt), a.ClinicId, a.ClinicName, a.Type })
            .GroupBy(a => (a.Time, a.ClinicId, a.ClinicName, a.Type))
            .OrderBy(g => g.Key.Time)
            .ThenBy(g => g.Key.ClinicName, StringComparer.Ordinal)
            .Select(g => new AppointmentSlot(
                $"{g.Key.Time:HHmm}-{g.Key.ClinicId}-{g.Key.Type}",
                g.Key.Time.ToString("HH:mm"),
                g.Count(),
                DashboardLabels.AppointmentType(g.Key.Type),
                g.Key.ClinicName))
            .ToList();

        return new AppointmentDay(today, slots);
    }

    /// <summary>The open cases due soonest (overdue first), and the total open.</summary>
    private async Task<CasesForAction> GetCasesAsync(CancellationToken cancellationToken)
    {
        var open = db.MedicalCases.AsNoTracking().Where(c => c.ResolvedAt == null && c.CrewMember.IsActive);

        var total = await open.CountAsync(cancellationToken);
        var rows = await open
            .OrderBy(c => c.DueDate)
            .ThenBy(c => c.CrewMember.FamilyName)
            .ThenBy(c => c.Id)
            .Take(CaseRows)
            .Select(c => new
            {
                c.Id,
                c.CrewMemberId,
                c.CrewMember.FamilyName,
                c.CrewMember.GivenName,
                c.Requirement,
                c.Status,
                c.DueDate,
            })
            .ToListAsync(cancellationToken);

        return new CasesForAction(total, rows.Select(c => new ActiveCaseItem(
            c.Id.ToString(),
            new CrewName(c.FamilyName, c.GivenName),
            c.Requirement,
            DashboardLabels.CaseStatus(c.Status),
            c.DueDate,
            c.CrewMemberId)).ToList());
    }

    /// <summary>The current client's calendar. "Now" stays in UTC, which Npgsql requires for timestamptz parameters.</summary>
    private async Task<ClientCalendar> GetClientCalendarAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId
            ?? throw new InvalidOperationException("The dashboard needs a current client.");
        var timeZoneId = await db.Clients.AsNoTracking()
            .Where(c => c.Id == clientId)
            .Select(c => c.TimeZoneId)
            .SingleAsync(cancellationToken);

        return new ClientCalendar(TimeZoneInfo.FindSystemTimeZoneById(timeZoneId), clock.GetUtcNow());
    }
}
