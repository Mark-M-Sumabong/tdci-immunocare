using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>Who is looking at a request, as the rules need it.</summary>
/// <param name="IsCreator">The viewer created the request.</param>
/// <param name="IsSubmitter">The viewer submitted it, or created it when older data has no submitter (can't approve it: four-eyes rule).</param>
/// <param name="CanCreate">Holds <c>medical-requests.create</c>.</param>
/// <param name="CanApprove">Holds <c>medical-requests.approve</c>.</param>
/// <param name="CanViewAuditTrail">Holds <c>medical-requests.view-audit-trail</c> (medical-request-audit-communication.md, A5): the Audit Trail tab.</param>
/// <param name="CanSchedule">Holds <c>medical-requests.schedule</c> (S2).</param>
/// <param name="CanUploadDocuments">Holds <c>medical-requests.upload-documents</c> (S2).</param>
/// <param name="CanTrackExamination">Holds <c>medical-requests.track-examination</c> (M2).</param>
/// <param name="CanViewClinicalDocuments">Holds <c>medical-requests.view-clinical-documents</c> (M6): also the per-test results (R3).</param>
/// <param name="CanRecordResults">Holds <c>medical-requests.record-results</c> (R2).</param>
/// <param name="CanViewClearance">Holds <c>medical-requests.view-clearance</c> (R3).</param>
/// <param name="CanFinalize">Holds <c>medical-requests.finalize</c> (section 13, F8).</param>
/// <param name="CanViewSlaAnalytics">Holds <c>medical-requests.view-sla-analytics</c> (medical-request-sla-tab.md, S9): the company figures on the SLA tab.</param>
/// <param name="CanViewCost">Holds <c>medical-requests.view-cost</c> (medical-request-cost-tab.md, C6): the Cost &amp; Coverage tab.</param>
/// <param name="CanViewAccessLog">Holds <c>medical-requests.view-access-log</c> (A5): the Audit Trail's access log and Access rows.</param>
/// <param name="CanEdit">Holds <c>medical-requests.edit</c> (medical-request-actions.md, Part 2, decision 5): Edit once approved.</param>
/// <param name="CanRequestReschedule">Holds <c>medical-requests.request-reschedule</c> (the same, decision 7): asking for a reschedule.</param>
/// <param name="CanEscalate">Holds <c>medical-requests.escalate</c> (the same, decision 11).</param>
/// <param name="CanReopen">Holds <c>medical-requests.reopen</c> (the same, decision 16).</param>
/// <param name="CanCancel">Holds <c>medical-requests.cancel</c> (the same, decision 13): asking to cancel once approved.</param>
public sealed record RequestViewerContext(
    bool IsCreator,
    bool IsSubmitter,
    bool CanCreate,
    bool CanApprove,
    bool CanViewAuditTrail,
    bool CanSchedule = false,
    bool CanUploadDocuments = false,
    bool CanTrackExamination = false,
    bool CanViewClinicalDocuments = false,
    bool CanRecordResults = false,
    bool CanViewClearance = false,
    bool CanFinalize = false,
    bool CanVerifyDocuments = false,
    bool CanViewSlaAnalytics = false,
    bool CanViewCost = false,
    bool CanViewAccessLog = false,
    bool CanViewCommunication = false,
    bool CanEdit = false,
    bool CanRequestReschedule = false,
    bool CanEscalate = false,
    bool CanReopen = false,
    bool CanCancel = false)
{
    /// <summary>
    /// The same viewer for a request they can only read, through their team or as view-all (medical-request-tracking.md,
    /// decision 1): what they may see stays, everything they could do is gone, so no tab or header offers it.
    /// </summary>
    public RequestViewerContext AsReadOnly() => this with
    {
        CanCreate = false,
        CanApprove = false,
        CanSchedule = false,
        CanUploadDocuments = false,
        CanTrackExamination = false,
        CanRecordResults = false,
        CanFinalize = false,
        CanVerifyDocuments = false,
        CanEdit = false,
        CanRequestReschedule = false,
        CanEscalate = false,
        CanReopen = false,
        CanCancel = false,
    };

    /// <summary>
    /// The same viewer for a request they can open only because a clarification was sent to them (medical-request-actions.md,
    /// X-20): reading only, and nothing clinical, no outcome, no cost and no audit trail, whatever permissions they hold.
    /// </summary>
    public RequestViewerContext AsAskedOnly() => AsReadOnly() with
    {
        CanViewClinicalDocuments = false,
        CanViewClearance = false,
        CanViewCost = false,
        CanViewAuditTrail = false,
        CanViewAccessLog = false,
    };
}

/// <summary>What the scheduling and examination actions depend on (S12, M13).</summary>
/// <param name="Confirmed">A Scheduled request confirmed with Confirm Schedule (S10).</param>
/// <param name="AppointmentDayReached">The appointment's date has come on the clinic's clock (check-in, M3).</param>
/// <param name="CheckedIn">An InProgress request whose check-in was recorded (M11).</param>
/// <param name="HasProceduresToUpdate">It has procedures Update Progress can change: any but the evaluation (M4, M7).</param>
/// <param name="TestsFinished">Checked in, and every test but the evaluation is Completed, Waived or Not Required (R10).</param>
/// <param name="HasResults">A ForReview request whose results were recorded (R11).</param>
/// <param name="Clearance">Its recorded clearance, for Finalize &amp; Release (F11); null without results.</param>
/// <param name="ChangePending">An Edit, Reschedule or Cancellation waits for approval (medical-request-actions.md, Part 2, decision 3).</param>
/// <param name="ReschedulePending">The change waiting is a Reschedule: the appointment isn't confirmed meanwhile.</param>
/// <param name="HasAppointment">It holds a clinic, date and time that a reschedule can move.</param>
/// <param name="EscalationOpen">An escalation is open: there is one at a time.</param>
/// <param name="Reopenable">A cancelled request still in time to reopen, without a copy or a pending reopening (decision 16).</param>
public sealed record RequestSchedulingFacts(
    bool Confirmed,
    int RescheduleCount,
    int MaxReschedules,
    bool AppointmentDayReached,
    bool CheckedIn = false,
    bool HasProceduresToUpdate = false,
    bool TestsFinished = false,
    bool HasResults = false,
    MedicalClearance? Clearance = null,
    bool ChangePending = false,
    bool HasAppointment = false,
    bool ReschedulePending = false,
    bool EscalationOpen = false,
    bool Reopenable = false)
{
    public static readonly RequestSchedulingFacts None = new(false, 0, SchedulingSettings.DefaultMaxReschedules, false);
}

/// <summary>
/// The request header's actions, in the header's order (S12, M13). Approve, Reject (section 9), Confirm Schedule,
/// Reschedule, Upload Document (section 10), Check In and Update Progress (section 11) work; the others' logic is
/// TODO(actions), and this decides only whether each is shown.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RequestAction>))]
public enum RequestAction
{
    [JsonStringEnumMemberName("edit")]
    Edit,

    [JsonStringEnumMemberName("approve")]
    Approve,

    [JsonStringEnumMemberName("reject")]
    Reject,

    [JsonStringEnumMemberName("confirm-schedule")]
    ConfirmSchedule,

    [JsonStringEnumMemberName("check-in")]
    CheckIn,

    [JsonStringEnumMemberName("reschedule")]
    Reschedule,

    [JsonStringEnumMemberName("update-progress")]
    UpdateProgress,

    [JsonStringEnumMemberName("record-results")]
    RecordResults,

    [JsonStringEnumMemberName("correct-results")]
    CorrectResults,

    [JsonStringEnumMemberName("finalize")]
    Finalize,

    [JsonStringEnumMemberName("upload-document")]
    UploadDocument,

    [JsonStringEnumMemberName("escalate")]
    Escalate,

    [JsonStringEnumMemberName("cancel")]
    Cancel,

    [JsonStringEnumMemberName("reopen")]
    Reopen,
}

/// <summary>Which actions a viewer may take on a request (medical-request-detail.md, decision 3 and section 9, A4). The one place this is decided.</summary>
public static class RequestActionPolicy
{
    public static IReadOnlyList<RequestAction> Allowed(
        MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts? scheduling = null)
    {
        scheduling ??= RequestSchedulingFacts.None;
        var actions = new List<RequestAction>(8);

        if (CanEdit(stage, viewer, scheduling))
        {
            actions.Add(RequestAction.Edit);
        }

        if (CanDecide(stage, viewer))
        {
            actions.Add(RequestAction.Approve);
            actions.Add(RequestAction.Reject);
        }

        if (CanConfirmSchedule(stage, viewer, scheduling))
        {
            actions.Add(RequestAction.ConfirmSchedule);
        }

        if (CanCheckIn(stage, viewer, scheduling))
        {
            actions.Add(RequestAction.CheckIn);
        }

        if (CanReschedule(stage, viewer, scheduling))
        {
            actions.Add(RequestAction.Reschedule);
        }

        if (CanUpdateProgress(stage, viewer, scheduling))
        {
            actions.Add(RequestAction.UpdateProgress);
        }

        if (CanRecordResults(stage, viewer, scheduling))
        {
            actions.Add(RequestAction.RecordResults);
        }

        if (CanCorrectResults(stage, viewer, scheduling))
        {
            actions.Add(RequestAction.CorrectResults);
        }

        if (CanFinalize(stage, viewer, scheduling))
        {
            actions.Add(RequestAction.Finalize);
        }

        if (viewer.CanUploadDocuments && StageDocumentService.StageOf(stage, scheduling.Confirmed, scheduling.CheckedIn, scheduling.HasResults) is not null)
        {
            actions.Add(RequestAction.UploadDocument);
        }

        // medical-request-actions.md, Part 2, X-5: any open status, beside a change that waits for approval.
        if (IsOpen(stage) && viewer.CanEscalate && !scheduling.EscalationOpen)
        {
            actions.Add(RequestAction.Escalate);
        }

        if (CanCancel(stage, viewer, scheduling))
        {
            actions.Add(RequestAction.Cancel);
        }

        // Part 2, decision 16. The copy is the requester's own draft, so they must be able to create requests.
        if (stage == MedicalRequestStage.Cancelled && viewer.CanReopen && viewer.CanCreate && scheduling.Reopenable)
        {
            actions.Add(RequestAction.Reopen);
        }

        return actions;
    }

    /// <summary>
    /// Edit (medical-request-actions.md, Part 2, decision 5): the creator before approval; once approved, until the
    /// check-in, whoever holds the edit permission. Not while another change waits for approval.
    /// </summary>
    public static bool CanEdit(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts scheduling) =>
        MedicalRequest.CanEdit(stage)
        && !scheduling.ChangePending
        && (stage == MedicalRequestStage.PendingApproval ? viewer.IsCreator && viewer.CanCreate : viewer.CanEdit);

    /// <summary>
    /// Cancel (medical-request-actions.md, Part 2, decision 13): at once while the request waits for approval, by its
    /// creator or an approver; after that asked for and approved, by whoever holds the cancel permission, until the
    /// results. Not while another change waits for approval.
    /// </summary>
    public static bool CanCancel(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts scheduling) =>
        MedicalRequest.CanCancel(stage)
            ? (viewer.IsCreator && viewer.CanCreate) || viewer.CanApprove
            : MedicalRequest.CanCancelWithApproval(stage) && viewer.CanCancel && !scheduling.ChangePending;

    /// <summary>Approve or reject: pending approval, an approver, and not the submitter (the four-eyes rule).</summary>
    public static bool CanDecide(MedicalRequestStage stage, RequestViewerContext viewer) =>
        stage == MedicalRequestStage.PendingApproval && viewer.CanApprove && !viewer.IsSubmitter;

    /// <summary>Confirm Schedule: approved, no reschedule waiting for approval, and the viewer can schedule (S3).</summary>
    public static bool CanConfirmSchedule(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts scheduling) =>
        stage == MedicalRequestStage.Approved && !scheduling.ReschedulePending && viewer.CanSchedule;

    /// <summary>
    /// Reschedule (medical-request-actions.md, Part 2, decision 7): an approved request's appointment, or a confirmed
    /// one, until check-in and under the limit, for whoever may ask for it. Not while another change waits for approval.
    /// A missed appointment can still be moved (M10).
    /// </summary>
    public static bool CanReschedule(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts scheduling) =>
        (stage == MedicalRequestStage.Approved || (stage == MedicalRequestStage.Scheduled && scheduling.Confirmed))
        && viewer.CanRequestReschedule
        && scheduling.HasAppointment
        && !scheduling.ChangePending
        && scheduling.RescheduleCount < scheduling.MaxReschedules;

    /// <summary>Check In: a confirmed schedule whose appointment day has come, and the viewer tracks the examination (M3).</summary>
    public static bool CanCheckIn(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts scheduling) =>
        stage == MedicalRequestStage.Scheduled && viewer.CanTrackExamination && scheduling.Confirmed && scheduling.AppointmentDayReached;

    /// <summary>
    /// Update Progress: checked in, with procedures to update, and the viewer tracks the examination (M4, M13). Kept
    /// once every procedure is finished, so a mistake can still be corrected until the results are recorded.
    /// </summary>
    public static bool CanUpdateProgress(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts scheduling) =>
        stage == MedicalRequestStage.InProgress && viewer.CanTrackExamination && scheduling.CheckedIn && scheduling.HasProceduresToUpdate;

    /// <summary>Record Results &amp; Clearance: checked in, every test finished, and the viewer records results (R10).</summary>
    public static bool CanRecordResults(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts scheduling) =>
        stage == MedicalRequestStage.InProgress && viewer.CanRecordResults && scheduling.CheckedIn && scheduling.TestsFinished;

    /// <summary>
    /// Correct Results (R7): recorded results in Results &amp; Clearance, whatever the outcome, until the request is
    /// finalized. The form shows every recorded value, so it also needs clinical access: nobody corrects what they can't see.
    /// </summary>
    public static bool CanCorrectResults(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts scheduling) =>
        stage == MedicalRequestStage.ForReview && scheduling.HasResults && viewer.CanRecordResults && ClearanceAccess.CanSeeClinicalResults(viewer);

    /// <summary>
    /// Finalize &amp; Release (F8, F11): recorded results in Results &amp; Clearance with an outcome other than Pending,
    /// the permission, and the outcome: nobody finalizes an outcome they can't see.
    /// </summary>
    public static bool CanFinalize(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts scheduling) =>
        stage == MedicalRequestStage.ForReview
        && scheduling is { HasResults: true, Clearance: { } clearance }
        && FinalizationRules.CanFinalize(clearance)
        && viewer.CanFinalize
        && ClearanceAccess.CanSeeOutcome(viewer);

    /// <summary>Submitted and not finished: something still has to happen.</summary>
    public static bool IsOpen(MedicalRequestStage stage) => stage is MedicalRequestStage.PendingApproval
        or MedicalRequestStage.Approved
        or MedicalRequestStage.Scheduled
        or MedicalRequestStage.InProgress
        or MedicalRequestStage.ForReview;
}

/// <summary>The detail page's tabs, in order (medical-request-detail.md, decision 9 and section 5).</summary>
public static class RequestDetailTabs
{
    public const string Overview = "overview";
    public const string RequestDetails = "request-details";
    public const string Documents = "documents";
    public const string ProcessTracking = "process-tracking";
    public const string Sla = "sla";
    public const string CostCoverage = "cost-coverage";
    public const string Notes = "notes";
    public const string AuditTrail = "audit-trail";

    public static readonly IReadOnlyList<string> All = [Overview, RequestDetails, Documents, ProcessTracking, Sla, CostCoverage, Notes, AuditTrail];

    /// <summary>
    /// Everyone who can open the request sees every tab but three: Audit Trail also needs
    /// <c>medical-requests.view-audit-trail</c> (medical-request-audit-communication.md, E1), Notes &amp; Communication
    /// needs <c>medical-requests.view-communication</c> (E2), and Cost &amp; Coverage needs <c>medical-requests.view-cost</c>
    /// (medical-request-cost-tab.md, E1).
    /// </summary>
    public static IReadOnlyList<string> Visible(RequestViewerContext viewer) =>
        All.Where(tab => tab switch
        {
            AuditTrail => viewer.CanViewAuditTrail,
            Notes => viewer.CanViewCommunication,
            CostCoverage => viewer.CanViewCost,
            _ => true,
        }).ToList();
}

/// <param name="ApproverRoles">The roles that can approve (their names in the client).</param>
/// <param name="Purpose">The request's purpose; only for <c>proceed-to-examination</c>.</param>
/// <param name="StartTime">The appointment's start on the clinic's clock, <c>HH:mm</c>; only for <c>proceed-to-examination</c>.</param>
/// <param name="Done">Procedures finished; only for <c>examination-in-progress</c> (M8).</param>
/// <param name="Total">Procedures to do, the evaluation not counted; only for <c>examination-in-progress</c>.</param>
/// <param name="ReceivingTeam">The team that receives the crew member (F6); only for the final keys.</param>
/// <param name="ValidUntil">The clearance's last valid day; only for <c>clearance-expired</c>.</param>
public sealed record NextActionParams(
    IReadOnlyList<string>? ApproverRoles = null,
    DateOnly? AppointmentDate = null,
    string? ClinicName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Purpose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StartTime = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Done = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Total = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReceivingTeam = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? ValidUntil = null);

/// <param name="Key">The browser's text key.</param>
/// <param name="YourTurn">The viewer is one of the people who can do it now.</param>
public sealed record NextActionView(string Key, NextActionParams Params, bool YourTurn);

/// <summary>What has to happen next, and whether it is the viewer's turn (medical-request-detail.md, section 3.2).</summary>
public static class NextActionResolver
{
    public const string ApprovalRequired = "approval-required";
    public const string AwaitingClinicScheduling = "awaiting-clinic-scheduling";
    public const string ExaminationScheduled = "examination-scheduled";
    public const string ProceedToExamination = "proceed-to-examination";
    public const string AwaitingResults = "awaiting-results";
    public const string ExaminationInProgress = "examination-in-progress";
    public const string AwaitingClinicianEvaluation = "awaiting-clinician-evaluation";
    public const string ClearanceReview = "clearance-review";

    // Results & Clearance (R10): one per clearance, and a neutral one for viewers who can't see the outcome (R3).
    public const string ProceedToFitToWork = "proceed-to-fit-to-work";
    public const string ReviewRestrictions = "review-restrictions";
    public const string NotCleared = "not-cleared";
    public const string FurtherEvaluationRequired = "further-evaluation-required";
    public const string ResultsReleased = "results-released";

    // Fit-to-Work / Final (F11): one per readiness, and a neutral one for viewers who can't see the outcome (R3).
    public const string OnboardingDeployment = "onboarding-deployment";
    public const string OnboardingWithRestrictions = "onboarding-with-restrictions";
    public const string ReplacementRequired = "replacement-required";
    public const string ClearanceExpired = "clearance-expired";
    public const string RequestCompleted = "request-completed";
    public const string None = "none";
    public const string RequestRejected = "request-rejected";
    public const string RequestCancelled = "request-cancelled";

    public static NextActionView Resolve(
        MedicalRequestStage stage,
        RequestViewerContext viewer,
        IReadOnlyList<string> approverRoles,
        DateOnly? appointmentDate,
        string? clinicName,
        ConfirmedScheduleFacts? confirmed = null,
        ExaminationProgressFacts? examination = null,
        RequestSchedulingFacts? scheduling = null,
        MedicalClearance? clearance = null,
        FinalOutcomeFacts? final = null) => stage switch
    {
        // The four-eyes rule: whoever submitted the request can't approve it.
        MedicalRequestStage.PendingApproval => new NextActionView(
            ApprovalRequired, new NextActionParams(ApproverRoles: approverRoles), RequestActionPolicy.CanDecide(stage, viewer)),
        // The clinic confirms the requested appointment (section 9, A6); staff with the permission record it (S12).
        MedicalRequestStage.Approved => new NextActionView(
            AwaitingClinicScheduling, new NextActionParams(AppointmentDate: appointmentDate, ClinicName: clinicName),
            RequestActionPolicy.CanConfirmSchedule(stage, viewer, scheduling ?? RequestSchedulingFacts.None)),
        // The crew member attends (S12); on the day, staff who track the examination record the check-in (M8).
        MedicalRequestStage.Scheduled when confirmed is not null => new NextActionView(
            ProceedToExamination,
            new NextActionParams(AppointmentDate: appointmentDate, ClinicName: clinicName, Purpose: confirmed.Purpose, StartTime: confirmed.StartTime),
            RequestActionPolicy.CanCheckIn(stage, viewer, scheduling ?? RequestSchedulingFacts.None)),
        // A Scheduled request without a confirmation record (older data) keeps its earlier Next Action (S10).
        MedicalRequestStage.Scheduled => new NextActionView(
            ExaminationScheduled, new NextActionParams(AppointmentDate: appointmentDate, ClinicName: clinicName), false),
        // Checked in (M8): the tests at the clinic, then the clinician's evaluation (recorded with the results, a later task).
        MedicalRequestStage.InProgress when examination is { Done: var done, Total: var total } && done < total => new NextActionView(
            ExaminationInProgress, new NextActionParams(ClinicName: clinicName, Done: done, Total: total),
            RequestActionPolicy.CanUpdateProgress(stage, viewer, scheduling ?? RequestSchedulingFacts.None)),
        MedicalRequestStage.InProgress when examination is not null => new NextActionView(
            AwaitingClinicianEvaluation, new NextActionParams(ApproverRoles: approverRoles),
            RequestActionPolicy.CanRecordResults(stage, viewer, scheduling ?? RequestSchedulingFacts.None)),
        // Results recorded (R10): by clearance for viewers who can see the outcome, neutral for the others (R3).
        MedicalRequestStage.ForReview when scheduling?.HasResults == true && !ClearanceAccess.CanSeeOutcome(viewer) => new NextActionView(
            ResultsReleased, new NextActionParams(), false),
        // Finalize & Release is the next step for the three final outcomes: the viewer's turn if they can finalize (F11).
        MedicalRequestStage.ForReview when scheduling?.HasResults == true && clearance is { } outcome => outcome switch
        {
            MedicalClearance.Cleared => new NextActionView(
                ProceedToFitToWork, new NextActionParams(), RequestActionPolicy.CanFinalize(stage, viewer, scheduling)),
            MedicalClearance.ConditionallyCleared => new NextActionView(
                ReviewRestrictions, new NextActionParams(), RequestActionPolicy.CanFinalize(stage, viewer, scheduling)),
            MedicalClearance.NotCleared => new NextActionView(
                NotCleared, new NextActionParams(), RequestActionPolicy.CanFinalize(stage, viewer, scheduling)),
            // A follow-up request is created in the wizard (TODO(follow-up-prefill)): the viewer's turn if they can create one.
            _ => new NextActionView(FurtherEvaluationRequired, new NextActionParams(), viewer.CanCreate),
        },
        // An InProgress request without a check-in record (older data) keeps its earlier Next Action (M11).
        MedicalRequestStage.InProgress => new NextActionView(AwaitingResults, new NextActionParams(), false),
        MedicalRequestStage.ForReview => new NextActionView(ClearanceReview, new NextActionParams(ApproverRoles: approverRoles), viewer.CanApprove),
        // Finalized (F11): by readiness for viewers who can see the outcome, neutral for the others (R3). The
        // receiving team isn't notified (outbox-dispatcher.md: the requester and the responsible person are), so the text doesn't claim it.
        MedicalRequestStage.Completed when final is not null && !ClearanceAccess.CanSeeOutcome(viewer) => new NextActionView(
            RequestCompleted, new NextActionParams(ReceivingTeam: final.ReceivingTeam), false),
        MedicalRequestStage.Completed when final is not null => final.Readiness switch
        {
            // A new request is created in the wizard (TODO(follow-up-prefill)): the viewer's turn if they can create one.
            ClearanceReadiness.Expired => new NextActionView(ClearanceExpired, new NextActionParams(ValidUntil: final.ValidUntil), viewer.CanCreate),
            ClearanceReadiness.ReadyForOnboarding => new NextActionView(
                OnboardingDeployment, new NextActionParams(ReceivingTeam: final.ReceivingTeam), false),
            ClearanceReadiness.ReadyWithRestrictions => new NextActionView(
                OnboardingWithRestrictions, new NextActionParams(ReceivingTeam: final.ReceivingTeam), false),
            _ => new NextActionView(ReplacementRequired, new NextActionParams(ReceivingTeam: final.ReceivingTeam), false),
        },
        MedicalRequestStage.Rejected => new NextActionView(RequestRejected, new NextActionParams(), false),
        MedicalRequestStage.Cancelled => new NextActionView(RequestCancelled, new NextActionParams(), false),
        _ => new NextActionView(None, new NextActionParams(), false),
    };
}

/// <summary>A finalized request's outcome for its Next Action (F11).</summary>
/// <param name="Readiness">As shown: Expired once Valid Until has passed (F5).</param>
public sealed record FinalOutcomeFacts(ClearanceReadiness Readiness, DateOnly? ValidUntil, string ReceivingTeam);

/// <summary>A checked-in request's procedures for its Next Action (M8): finished out of all, the evaluation not counted.</summary>
public sealed record ExaminationProgressFacts(int Done, int Total);

/// <summary>A confirmed schedule's details for its Next Action (S12).</summary>
/// <param name="StartTime"><c>HH:mm</c> on the clinic's clock.</param>
public sealed record ConfirmedScheduleFacts(string Purpose, string? StartTime);

/// <param name="Purpose">The purpose's name, e.g. "PEME (Pre-Employment Medical Examination)".</param>
public sealed record CalloutParams(string Purpose, IReadOnlyList<string> ApproverRoles);

/// <param name="Key">The browser's text key, one per status.</param>
public sealed record CalloutView(string Key, CalloutParams Params);

public sealed record ChecklistItem(string Key, bool Done);

/// <summary>The Request Initiation Summary card: its callout and checklist (medical-request-detail.md, section 3.2).</summary>
public static class InitiationSummary
{
    public const string InformationCaptured = "information-captured";
    public const string PriorityAndTargetSet = "priority-and-target-set";
    public const string DocumentsListed = "documents-listed";
    public const string SubmittedToApproval = "submitted-to-approval";

    public static CalloutView Callout(MedicalRequestStage stage, string purpose, IReadOnlyList<string> approverRoles) => new(
        stage switch
        {
            MedicalRequestStage.PendingApproval => "pending-approval",
            MedicalRequestStage.Approved => "approved",
            MedicalRequestStage.Scheduled => "scheduled",
            MedicalRequestStage.InProgress => "in-examination",
            MedicalRequestStage.ForReview => "results-review",
            MedicalRequestStage.Completed => "completed",
            MedicalRequestStage.Rejected => "rejected",
            MedicalRequestStage.Cancelled => "cancelled",
            _ => "draft",
        },
        new CalloutParams(purpose, approverRoles));

    /// <summary>
    /// From the readiness snapshot stored at submission and the status history: what was true when the request was
    /// submitted, never a live re-check. A request without a snapshot (older data) shows the first three as not done.
    /// </summary>
    public static IReadOnlyList<ChecklistItem> Checklist(
        SubmissionReadinessSnapshot? snapshot,
        MedicalRequestStage stage,
        IReadOnlyList<StatusChangeView> history)
    {
        bool Passed(string key) => snapshot?.Rules.Any(r => r.Key == key && r.Passed) == true;

        var details = Passed(ReadinessRuleKeys.RequestDetails);
        var submitted = history.Any(h => h.ToStatus == MedicalRequestStage.PendingApproval)
                        || RequestMilestones.Rank(stage) >= 0;
        return
        [
            new(InformationCaptured, details && Passed(ReadinessRuleKeys.ServiceCoverage)),
            new(PriorityAndTargetSet, details),
            new(DocumentsListed, Passed(ReadinessRuleKeys.RequiredDocuments)),
            new(SubmittedToApproval, submitted),
        ];
    }
}
