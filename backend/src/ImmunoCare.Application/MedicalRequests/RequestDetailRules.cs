using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>Who is looking at a request, as the rules need it.</summary>
/// <param name="IsCreator">The viewer created the request.</param>
/// <param name="IsSubmitter">The viewer submitted it, or created it when older data has no submitter (can't approve it: four-eyes rule).</param>
/// <param name="CanCreate">Holds <c>medical-requests.create</c>.</param>
/// <param name="CanApprove">Holds <c>medical-requests.approve</c>.</param>
/// <param name="CanViewAudit">Holds <c>audit.view</c>.</param>
/// <param name="CanSchedule">Holds <c>medical-requests.schedule</c> (S2).</param>
/// <param name="CanUploadDocuments">Holds <c>medical-requests.upload-documents</c> (S2).</param>
public sealed record RequestViewerContext(
    bool IsCreator,
    bool IsSubmitter,
    bool CanCreate,
    bool CanApprove,
    bool CanViewAudit,
    bool CanSchedule = false,
    bool CanUploadDocuments = false);

/// <summary>What the scheduling actions depend on (S12).</summary>
/// <param name="Confirmed">A Scheduled request confirmed with Confirm Schedule (S10).</param>
/// <param name="AppointmentStarted">The appointment's start time has been reached on the clinic's clock.</param>
public sealed record RequestSchedulingFacts(bool Confirmed, int RescheduleCount, int MaxReschedules, bool AppointmentStarted)
{
    public static readonly RequestSchedulingFacts None = new(false, 0, SchedulingSettings.DefaultMaxReschedules, false);
}

/// <summary>
/// The request header's actions, in the header's order (S12). Approve, Reject (section 9), Confirm Schedule,
/// Reschedule and Upload Document (section 10) work; the others' logic is TODO(actions), and this decides only
/// whether each is shown.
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

    [JsonStringEnumMemberName("reschedule")]
    Reschedule,

    [JsonStringEnumMemberName("upload-document")]
    UploadDocument,

    [JsonStringEnumMemberName("escalate")]
    Escalate,

    [JsonStringEnumMemberName("cancel")]
    Cancel,
}

/// <summary>Which actions a viewer may take on a request (medical-request-detail.md, decision 3 and section 9, A4). The one place this is decided.</summary>
public static class RequestActionPolicy
{
    public static IReadOnlyList<RequestAction> Allowed(
        MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts? scheduling = null)
    {
        scheduling ??= RequestSchedulingFacts.None;
        var owner = viewer.IsCreator && viewer.CanCreate;
        var actions = new List<RequestAction>(8);

        // Editing after submission reopens the request before approval; after approval it needs a change request (later).
        if (stage == MedicalRequestStage.PendingApproval && owner)
        {
            actions.Add(RequestAction.Edit);
        }

        if (CanDecide(stage, viewer))
        {
            actions.Add(RequestAction.Approve);
            actions.Add(RequestAction.Reject);
        }

        if (CanConfirmSchedule(stage, viewer))
        {
            actions.Add(RequestAction.ConfirmSchedule);
        }

        if (CanReschedule(stage, viewer, scheduling))
        {
            actions.Add(RequestAction.Reschedule);
        }

        if (viewer.CanUploadDocuments && StageDocumentService.StageOf(stage, scheduling.Confirmed) is not null)
        {
            actions.Add(RequestAction.UploadDocument);
        }

        if (IsOpen(stage) && (owner || viewer.CanApprove))
        {
            actions.Add(RequestAction.Escalate);
        }

        // The transitions allow cancelling until the examination starts.
        if (MedicalRequest.CanTransition(stage, MedicalRequestStage.Cancelled) && stage != MedicalRequestStage.Draft && (owner || viewer.CanApprove))
        {
            actions.Add(RequestAction.Cancel);
        }

        return actions;
    }

    /// <summary>Approve or reject: pending approval, an approver, and not the submitter (the four-eyes rule).</summary>
    public static bool CanDecide(MedicalRequestStage stage, RequestViewerContext viewer) =>
        stage == MedicalRequestStage.PendingApproval && viewer.CanApprove && !viewer.IsSubmitter;

    /// <summary>Confirm Schedule: approved, and the viewer can schedule (S3).</summary>
    public static bool CanConfirmSchedule(MedicalRequestStage stage, RequestViewerContext viewer) =>
        stage == MedicalRequestStage.Approved && viewer.CanSchedule;

    /// <summary>Reschedule: a confirmed schedule, under the limit, before the appointment (S5).</summary>
    public static bool CanReschedule(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts scheduling) =>
        stage == MedicalRequestStage.Scheduled
        && viewer.CanSchedule
        && scheduling.Confirmed
        && scheduling.RescheduleCount < scheduling.MaxReschedules
        && !scheduling.AppointmentStarted;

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

    /// <summary>Everyone who can open the request sees every tab but Audit Trail, which also needs <c>audit.view</c>.</summary>
    public static IReadOnlyList<string> Visible(RequestViewerContext viewer) =>
        All.Where(tab => tab != AuditTrail || viewer.CanViewAudit).ToList();
}

/// <param name="ApproverRoles">The roles that can approve (their names in the client).</param>
/// <param name="Purpose">The request's purpose; only for <c>proceed-to-examination</c>.</param>
/// <param name="StartTime">The appointment's start on the clinic's clock, <c>HH:mm</c>; only for <c>proceed-to-examination</c>.</param>
public sealed record NextActionParams(
    IReadOnlyList<string>? ApproverRoles = null,
    DateOnly? AppointmentDate = null,
    string? ClinicName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Purpose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StartTime = null);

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
    public const string ClearanceReview = "clearance-review";
    public const string None = "none";
    public const string RequestRejected = "request-rejected";
    public const string RequestCancelled = "request-cancelled";

    public static NextActionView Resolve(
        MedicalRequestStage stage,
        RequestViewerContext viewer,
        IReadOnlyList<string> approverRoles,
        DateOnly? appointmentDate,
        string? clinicName,
        ConfirmedScheduleFacts? confirmed = null) => stage switch
    {
        // The four-eyes rule: whoever submitted the request can't approve it.
        MedicalRequestStage.PendingApproval => new NextActionView(
            ApprovalRequired, new NextActionParams(ApproverRoles: approverRoles), RequestActionPolicy.CanDecide(stage, viewer)),
        // The clinic confirms the requested appointment (section 9, A6); staff with the permission record it (S12).
        MedicalRequestStage.Approved => new NextActionView(
            AwaitingClinicScheduling, new NextActionParams(AppointmentDate: appointmentDate, ClinicName: clinicName),
            RequestActionPolicy.CanConfirmSchedule(stage, viewer)),
        // The crew member attends; nobody in ImmunoCare has to act (S12).
        MedicalRequestStage.Scheduled when confirmed is not null => new NextActionView(
            ProceedToExamination,
            new NextActionParams(AppointmentDate: appointmentDate, ClinicName: clinicName, Purpose: confirmed.Purpose, StartTime: confirmed.StartTime),
            false),
        // A Scheduled request without a confirmation record (older data) keeps its earlier Next Action (S10).
        MedicalRequestStage.Scheduled => new NextActionView(
            ExaminationScheduled, new NextActionParams(AppointmentDate: appointmentDate, ClinicName: clinicName), false),
        MedicalRequestStage.InProgress => new NextActionView(AwaitingResults, new NextActionParams(), false),
        MedicalRequestStage.ForReview => new NextActionView(ClearanceReview, new NextActionParams(ApproverRoles: approverRoles), viewer.CanApprove),
        MedicalRequestStage.Rejected => new NextActionView(RequestRejected, new NextActionParams(), false),
        MedicalRequestStage.Cancelled => new NextActionView(RequestCancelled, new NextActionParams(), false),
        _ => new NextActionView(None, new NextActionParams(), false),
    };
}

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
