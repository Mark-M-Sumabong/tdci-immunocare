namespace ImmunoCare.Domain.Medical;

/// <summary>
/// Lifecycle of a medical request, in order. The API calls this the request's "status".
/// Stored by name: new values can be added anywhere, but never rename one.
/// </summary>
public enum MedicalRequestStage
{
    /// <summary>Being prepared in the Create Medical Request wizard; not submitted, and not counted on the dashboard.</summary>
    Draft,

    /// <summary>
    /// Submitted (Step 5) and waiting for an approver (a user with <c>medical-requests.approve</c>; the submitter
    /// can't approve their own). Was <c>Requested</c> until the request detail page (medical-request-detail.md,
    /// decision 1); the migration renamed the stored values.
    /// </summary>
    PendingApproval,

    /// <summary>Approved; waiting for the clinic to confirm the schedule. The SLA clock starts here.</summary>
    Approved,

    /// <summary>Turned down by an approver. Ends the request; it releases its clinic slot.</summary>
    Rejected,

    /// <summary>Booked with a clinic ("Clinic Scheduled").</summary>
    Scheduled,

    /// <summary>The examination is under way or done; results pending ("Medical Examination").</summary>
    InProgress,

    /// <summary>Results waiting for HR or medical review ("Results &amp; Clearance").</summary>
    ForReview,

    /// <summary>Reviewed and closed; crew cleared ("Fit-to-Work / Final"). The SLA clock stops here.</summary>
    Completed,

    /// <summary>Withdrawn or discarded (section 14.3). Nothing sets it yet; cancelling comes with its own workflow. It releases its clinic slot.</summary>
    Cancelled,
}
