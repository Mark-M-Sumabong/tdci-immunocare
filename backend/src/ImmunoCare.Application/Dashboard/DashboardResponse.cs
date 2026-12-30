using System.Text.Json.Serialization;
using ImmunoCare.Application.Workforce;

namespace ImmunoCare.Application.Dashboard;

// Response of GET /api/dashboard. Each record mirrors a frontend type in
// frontend/src/features/dashboard/*.ts; JSON property names are camelCase.

/// <summary>Everything the dashboard shows, calculated from the database in one call.</summary>
public sealed record DashboardResponse(
    DashboardPeriod Period,
    DateTimeOffset GeneratedAt,
    DashboardSummary Summary,
    RequestPipelineCounts Pipeline,
    IReadOnlyList<DashboardInsight> Insights,
    AppointmentDay Appointments,
    CrewForAttention Attention,
    IReadOnlyList<ComplianceRate> Compliance,
    IReadOnlyList<ReadinessTrendPoint> ReadinessTrend,
    TurnaroundSummary Turnaround,
    IReadOnlyList<RequestTypeCount> RequestTypes);

/// <summary>The dates the period-based figures cover: 1 January of this year to today.</summary>
public sealed record DashboardPeriod(DateOnly From, DateOnly To);

/// <summary>KPI cards and readiness donut.</summary>
/// <param name="ReadyForDeployment">Medically ready, and marked available for deployment.</param>
/// <param name="MedicalCompliancePercent">Compliant crew, as in the records hub.</param>
/// <param name="MedicalComplianceChangePoints">Against the end of last month, in percentage points; null when nobody had a record yet.</param>
public sealed record DashboardSummary(
    int TotalCrew,
    int MedicallyReady,
    int InProcess,
    int ForAction,
    int AppointmentsToday,
    int ReadyForDeployment,
    double MedicalCompliancePercent,
    double? MedicalComplianceChangePoints,
    double ReadinessTargetPercent);

/// <summary>Open requests per stage now, and requests completed in the period.</summary>
public sealed record RequestPipelineCounts(int Requested, int Scheduled, int InProgress, int ForReview, int Completed);

/// <param name="Kind">positive, warning, trend, suggestion or info.</param>
public sealed record DashboardInsight(string Id, string Kind, string Text, string? Detail);

/// <summary>Today's appointments grouped into slots (same time, clinic and type).</summary>
public sealed record AppointmentDay(DateOnly Date, IReadOnlyList<AppointmentSlot> Appointments);

/// <param name="Time">Local start time, "HH:mm".</param>
public sealed record AppointmentSlot(string Id, string Time, int CrewCount, string Type, string Clinic);

/// <summary>Workforce Readiness's Needs Attention: joining soon, not ready, and nothing will finish in time.</summary>
/// <param name="Items">The soonest to join; null for a viewer without <c>workforce.view</c>, who gets the number only.</param>
public sealed record CrewForAttention(int TotalCount, IReadOnlyList<AttentionCrewItem>? Items);

/// <param name="Blocker">The main one, worded for viewers without clinical access.</param>
/// <param name="Progress"><c>none</c> or <c>late</c>: someone whose request finishes in time isn't listed.</param>
/// <param name="CrewMemberId">Server-side only (not sent): whose record is shown, for the access log.</param>
public sealed record AttentionCrewItem(
    string EmployeeNumber,
    string Name,
    string Vessel,
    DateOnly JoiningDate,
    int DaysToJoining,
    WorkforceBlockerView? Blocker,
    string Progress,
    [property: JsonIgnore] int CrewMemberId = 0);

/// <summary>A certificate type that someone needs, and the share of them with a valid one.</summary>
/// <param name="Key">The type's code in lower case, e.g. medical-certificate.</param>
public sealed record ComplianceRate(string Key, string Label, double Percent);

/// <param name="Month">"YYYY-MM".</param>
public sealed record ReadinessTrendPoint(string Month, double ReadyPercent, double TargetPercent);

/// <summary>Average days from request to clearance; null when no request was completed in that window.</summary>
public sealed record TurnaroundSummary(double? AverageDays, double? PreviousAverageDays, int WindowDays);

public sealed record RequestTypeCount(string Key, string Label, int Count);
