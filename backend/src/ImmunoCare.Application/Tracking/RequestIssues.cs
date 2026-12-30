using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

/// <summary>Why a request counts under With Issues (medical-request-tracking.md, decision 4). For business review.</summary>
public static class RequestIssueCodes
{
    public const string SlaBreached = "sla-breached";
    public const string SlaAtRisk = "sla-at-risk";
    public const string EscalationOpen = "escalation-open";
    public const string DocumentRejected = "document-rejected";
    public const string DocumentMissing = "document-missing";
    public const string ApprovalOverdue = "approval-overdue";
    public const string AppointmentPassed = "appointment-passed";
}

/// <summary>What the issue rules need about a request.</summary>
/// <param name="AppointmentTimeZoneId">The clinic's zone; null uses the company's calendar.</param>
/// <param name="Steps">The process snapshot's steps, for the Approval step's target; null uses the standard ones.</param>
/// <param name="Requirements">Its requirements snapshot; empty for older requests.</param>
/// <param name="Documents">Its documents, superseded ones included.</param>
public sealed record RequestIssueFacts(
    SlaFacts Sla,
    DateOnly? AppointmentDate,
    string? AppointmentTimeZoneId,
    bool EscalationOpen,
    IReadOnlyList<ProcessStep>? Steps,
    IReadOnlyList<RequirementData> Requirements,
    IReadOnlyList<ReviewDocumentData> Documents)
{
    /// <summary>When its approval waited for a clarification; that time doesn't count (medical-request-actions.md, X-18).</summary>
    public IReadOnlyList<PausedInterval> Paused { get; init; } = [];
}

/// <summary>
/// The With Issues rules, on open requests only. Every one can be seen today by anyone who opens the request: a
/// "Not Cleared" outcome is never one, because the count would reveal it, and no document is named.
/// </summary>
public static class RequestIssueRules
{
    public static IReadOnlyList<string> Evaluate(RequestIssueFacts facts, WorkingCalendar calendar, DateTimeOffset now)
    {
        var stage = facts.Sla.Stage;
        if (!RequestActionPolicy.IsOpen(stage))
        {
            return [];
        }

        var issues = new List<string>();
        switch (SlaCalculator.Calculate(facts.Sla, calendar, now).Status)
        {
            case SlaStatus.Breached:
                issues.Add(RequestIssueCodes.SlaBreached);
                break;
            case SlaStatus.AtRisk:
                issues.Add(RequestIssueCodes.SlaAtRisk);
                break;
        }

        if (facts.EscalationOpen)
        {
            issues.Add(RequestIssueCodes.EscalationOpen);
        }

        var (rejected, missing) = Documents(facts.Requirements, facts.Documents);
        if (rejected)
        {
            issues.Add(RequestIssueCodes.DocumentRejected);
        }

        if (missing)
        {
            issues.Add(RequestIssueCodes.DocumentMissing);
        }

        if (ApprovalOverdue(facts, calendar, now))
        {
            issues.Add(RequestIssueCodes.ApprovalOverdue);
        }

        if (AppointmentPassed(stage, facts.AppointmentDate, facts.AppointmentTimeZoneId, calendar, now))
        {
            issues.Add(RequestIssueCodes.AppointmentPassed);
        }

        return issues;
    }

    /// <summary>Whether a needed document was rejected and not replaced, and whether one is missing; also when the documents reminder applies.</summary>
    public static (bool Rejected, bool Missing) Documents(IReadOnlyList<RequirementData> requirements, IReadOnlyList<ReviewDocumentData> documents)
    {
        var superseded = DocumentReviewRules.Superseded(documents);
        var rejected = false;
        var missing = false;
        foreach (var requirement in requirements.Where(r => r.Needed && !DocumentReviewRules.Met(r, documents, superseded)))
        {
            // Not met: every current document of the type was rejected, or there is none.
            if (documents.Any(d => d.DocumentTypeId == requirement.DocumentTypeId && !superseded.Contains(d.Id)))
            {
                rejected = true;
            }
            else
            {
                missing = true;
            }
        }

        return (rejected, missing);
    }

    /// <summary>Pending Approval for longer than the Approval step's target, in working time since the submission without the paused time.</summary>
    private static bool ApprovalOverdue(RequestIssueFacts facts, WorkingCalendar calendar, DateTimeOffset now)
    {
        if (facts.Sla is not { Stage: MedicalRequestStage.PendingApproval, RequestedAt: { } submitted })
        {
            return false;
        }

        if (facts.Paused.Count > 0)
        {
            return ApprovalTiming.OfRequest(submitted, facts.Steps, facts.Paused, calendar, now) is { Overdue: true };
        }

        var target = (facts.Steps ?? StandardProcessDefinition.Steps).FirstOrDefault(s => s.Key == RequestMilestones.Approved)?.TargetWorkingDays;
        return target is { } days && calendar.WorkingTimeInDays(submitted, now) > days;
    }

    /// <summary>The appointment day has ended without a check-in (a check-in moves the request on to Medical Examination).</summary>
    /// <param name="timeZoneId">The clinic's zone; null uses the company's calendar.</param>
    public static bool AppointmentPassed(
        MedicalRequestStage stage, DateOnly? appointmentDate, string? timeZoneId, WorkingCalendar calendar, DateTimeOffset now) =>
        stage is MedicalRequestStage.Approved or MedicalRequestStage.Scheduled
        && appointmentDate is { } date
        && (timeZoneId is { } zone ? LocalNow.In(zone, now).Today : calendar.DateOf(now)) > date;
}
