using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.PemeCertificates;

// What each open PEME waits for, since when, and who acts (peme-certificates.md, section 3.2). All pure.

/// <summary>The one thing an open PEME waits for, in the order it goes through them.</summary>
public enum PemeWait
{
    Answer,
    Approval,
    Missed,
    Confirmation,
    Appointment,
    Examination,
    Results,

    /// <summary>The clearance is Pending. Reveals an outcome.</summary>
    Evaluation,

    /// <summary>Any other clearance is recorded. Reveals that it isn't Pending.</summary>
    Release,

    /// <summary>Either of those two, for someone who may not see outcomes.</summary>
    UnderReview,
}

/// <summary>What the rules need about one submitted PEME.</summary>
/// <param name="StageSince">When it reached its stage, from the status history.</param>
/// <param name="AppointmentTimeZoneId">The clinic's zone; null uses the company's calendar.</param>
/// <param name="AnsweredAt">The last answer to an approver's question: the approval waits again from there.</param>
/// <param name="CheckedIn">Its check-in was recorded; an older request may be at the clinic without one.</param>
/// <param name="Tests">Its procedures but the Fit-to-Work evaluation, which is recorded with the results.</param>
/// <param name="TestsFinished">Of those, the ones Completed, Waived or Not Required.</param>
/// <param name="Clearance">Outcome: never in an answer without <see cref="ClearanceAccess"/>.</param>
public sealed record PemeFacts(
    MedicalRequestStage Stage,
    DateTimeOffset StageSince,
    DateOnly TargetDate,
    DateOnly? AppointmentDate = null,
    string? AppointmentTimeZoneId = null,
    DateTimeOffset? QuestionSentAt = null,
    DateTimeOffset? AnsweredAt = null,
    bool CheckedIn = false,
    int Tests = 0,
    int TestsFinished = 0,
    DateTimeOffset? LastTestFinishedAt = null,
    DateTimeOffset? ResultsRecordedAt = null,
    MedicalClearance? Clearance = null);

/// <param name="Since">On the company's calendar; a missed appointment's own day.</param>
public sealed record PemeWaiting(PemeWait For, DateOnly Since);

public static class PemeRules
{
    /// <summary>Null when it isn't open: a draft, or completed, rejected or cancelled.</summary>
    /// <param name="canSeeOutcome"><see cref="ClearanceAccess.CanSeeOutcome"/>, for this request.</param>
    public static PemeWaiting? WaitingFor(PemeFacts facts, bool canSeeOutcome, WorkingCalendar calendar, DateTimeOffset now)
    {
        PemeWaiting Since(PemeWait wait, DateTimeOffset? began = null) => new(wait, calendar.DateOf(began ?? facts.StageSince));

        switch (facts.Stage)
        {
            case MedicalRequestStage.PendingApproval:
                return facts.QuestionSentAt is { } sent ? Since(PemeWait.Answer, sent) : Since(PemeWait.Approval, facts.AnsweredAt);
            case MedicalRequestStage.Approved or MedicalRequestStage.Scheduled
                when RequestIssueRules.AppointmentPassed(facts.Stage, facts.AppointmentDate, facts.AppointmentTimeZoneId, calendar, now):
                return new PemeWaiting(PemeWait.Missed, facts.AppointmentDate!.Value);
            case MedicalRequestStage.Approved:
                return Since(PemeWait.Confirmation);
            case MedicalRequestStage.Scheduled:
                return Since(PemeWait.Appointment);
            case MedicalRequestStage.InProgress:
                return facts.CheckedIn && facts.TestsFinished >= facts.Tests
                    ? Since(PemeWait.Results, facts.LastTestFinishedAt)
                    : Since(PemeWait.Examination);
            case MedicalRequestStage.ForReview when facts is { ResultsRecordedAt: { } recorded, Clearance: { } clearance }:
                return Since(
                    !canSeeOutcome ? PemeWait.UnderReview : clearance == MedicalClearance.Pending ? PemeWait.Evaluation : PemeWait.Release,
                    recorded);
            case MedicalRequestStage.ForReview:
                return Since(PemeWait.Results);
            default:
                return null;
        }
    }

    /// <summary>
    /// Won't finish in time: the target date has passed, or is after the next joining. Workforce Readiness's rule, except
    /// that a passed target counts without a joining too.
    /// </summary>
    /// <param name="joining">The crew member's next one; null or overdue: there is no date to be late for.</param>
    public static bool IsLate(MedicalRequestStage stage, DateOnly targetDate, PlannedJoining? joining, DateOnly today) =>
        new WorkforceRequest(0, stage, StandardLookups.PemeCode, targetDate) is var request
        && request.IsOpen
        && (targetDate < today || !request.IsInTimeFor(joining, today));

    /// <summary>The steps this viewer can see and filter by.</summary>
    public static IReadOnlyList<PemeWait> Visible(bool canSeeOutcome) =>
        [.. Enum.GetValues<PemeWait>().Where(w => w switch
        {
            PemeWait.Evaluation or PemeWait.Release => canSeeOutcome,
            PemeWait.UnderReview => !canSeeOutcome,
            _ => true,
        })];
}

public static class PemeCertificateCodes
{
    public static string Of(CertificateRenewal renewal) => renewal switch
    {
        CertificateRenewal.NotStarted => "not-started",
        CertificateRenewal.WontFinishInTime => "late",
        CertificateRenewal.InProgress => "in-progress",
        _ => throw new ArgumentOutOfRangeException(nameof(renewal), renewal, null),
    };

    public static string Of(PemeWait wait) => wait switch
    {
        PemeWait.Answer => "answer",
        PemeWait.Approval => "approval",
        PemeWait.Missed => "missed",
        PemeWait.Confirmation => "confirmation",
        PemeWait.Appointment => "appointment",
        PemeWait.Examination => "examination",
        PemeWait.Results => "results",
        PemeWait.Evaluation => "evaluation",
        PemeWait.Release => "release",
        PemeWait.UnderReview => "under-review",
        _ => throw new ArgumentOutOfRangeException(nameof(wait), wait, null),
    };
}
