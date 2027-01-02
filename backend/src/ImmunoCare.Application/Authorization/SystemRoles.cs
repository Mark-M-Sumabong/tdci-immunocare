using static ImmunoCare.Application.Authorization.Permissions;

namespace ImmunoCare.Application.Authorization;

/// <summary>
/// The standard roles every client gets. They are created for each client and kept in step with this
/// list at every start of the API. The names and permission sets are a proposal for the dev lead and
/// product owner to confirm (see docs/modules/module-11a-roles-permissions-backend.md).
/// </summary>
public static class SystemRoles
{
    public const string Administrator = "ADMINISTRATOR";
    public const string MedicalOfficer = "MEDICAL-OFFICER";
    public const string CrewingOfficer = "CREWING-OFFICER";
    public const string Viewer = "VIEWER";

    // Approvers and escalation recipients for request actions (medical-request-actions.md, decision 1). They hold
    // the view and communication permissions, and the three that receive escalations may resolve them: deciding a step
    // needs the step's role, not a permission. Nobody is given them by the seed.
    public const string HrManager = "HR-MANAGER";
    public const string ManningManager = "MANNING-MANAGER";
    public const string TeamLead = "TEAM-LEAD";
    public const string OperationsHead = "OPERATIONS-HEAD";
    public const string ClinicCoordinator = "CLINIC-COORDINATOR";

    /// <summary>
    /// Everyone who works on or decides a request reads and posts in its communication (IM-232). Who viewed a request
    /// (view-access-log) and the integrity check stay with the Administrator. Declared before <see cref="All"/>, which uses it.
    /// </summary>
    private static readonly string[] Discusses = [MedicalRequestsViewCommunication, MedicalRequestsPostMessage];

    /// <summary>
    /// The roles that create requests also run them: submit, confirm the clinic's schedule, upload, follow the examination,
    /// edit after approval, and release once the outcome is known. The Crewing Officer does it for their own requests, the
    /// Medical Officer for any submitted one (medical-request-lifecycle.md). Declared before <see cref="All"/>, which uses it.
    /// </summary>
    private static readonly string[] RunsRequests =
    [
        MedicalRequestsSubmit, MedicalRequestsSchedule, MedicalRequestsUploadDocuments, MedicalRequestsTrackExamination,
        MedicalRequestsEdit, MedicalRequestsViewClearance, MedicalRequestsFinalize,
    ];

    public static readonly IReadOnlyList<SystemRole> All =
    [
        new(
            Administrator,
            "Administrator",
            "Everything, including user management.",
            Permissions.All.Select(p => p.Code).ToArray()),
        new(
            MedicalOfficer,
            "Medical Officer",
            "Medical work: requests, approvals, crew medical records, PEME and certificates.",
            [
                DashboardView,
                MedicalRequestsView, MedicalRequestsCreate, MedicalRequestsApprove, MedicalRequestsEscalate, MedicalRequestsRequestReschedule,
                MedicalRequestsCancel, MedicalRequestsReopen,
                .. Discusses, MedicalRequestsManageNoteItems, MedicalRequestsRecordExternalMessage, MedicalRequestsSendExternalUpdate,
                MedicalRequestsViewAuditTrail,
                .. RunsRequests, MedicalRequestsVerifyDocuments, MedicalRequestsRecordResults, MedicalRequestsViewClinicalDocuments,
                MedicalRequestsViewSlaAnalytics,
                MedicalRequestsViewTeam, MedicalRequestsViewAll, MedicalRequestsExport, MedicalRequestsAssign, MedicalRequestsSendCrewReminder,
                MedicalRequestsLink,
                MedicalRequestsViewApprovalsQueue, MedicalRequestsBulkApprove, MedicalRequestsRespondClarification,
                CrewRecordsView, CrewRecordsEdit, CrewRecordsViewClinical, CrewRecordsRequestUpdate, CrewRecordsExport,
                CrewRecordsUploadCertificate, CrewRecordsGenerateSummary, CrewRecordsShareSummary,
                CrewRecordsCreateClearance, CrewRecordsApproveClearance, CrewRecordsRevokeClearance, CrewRecordsVerifyClearance,
                CrewRecordsViewCompliance, CrewRecordsExportCompliance, CrewRecordsScheduleReview,
                ClinicsView,
                PemeView, PemeManage, PemeExport,
                WorkforceView, WorkforceExport,
                ReportsView,
            ]),
        new(
            CrewingOfficer,
            "Crewing Officer",
            "Deployment work: requests and readiness, without access to crew medical records.",
            [
                DashboardView,
                MedicalRequestsView, MedicalRequestsCreate, MedicalRequestsEscalate, MedicalRequestsRequestReschedule,
                MedicalRequestsCancel, MedicalRequestsReopen,
                .. Discusses, MedicalRequestsManageNoteItems, MedicalRequestsRecordExternalMessage, MedicalRequestsSendExternalUpdate,
                .. RunsRequests, MedicalRequestsViewCost,
                MedicalRequestsViewTeam, MedicalRequestsExport, MedicalRequestsAssign, MedicalRequestsSendCrewReminder, MedicalRequestsLink,
                MedicalRequestsRespondClarification,
                CrewRecordsVerifyClearance,
                ClinicsView,
                PemeView, PemeExport,
                WorkforceView, WorkforceExport,
                ReportsView,
            ]),
        new(
            Viewer,
            "Viewer",
            "Read-only overview: the dashboard and reports.",
            [DashboardView, ReportsView]),
        Approver(HrManager, "HR Manager", "Approves request changes and cancellations, and receives escalations.",
            MedicalRequestsResolveEscalation, MedicalRequestsManageNoteItems, MedicalRequestsViewAuditTrail,
            MedicalRequestsViewCost, MedicalRequestsViewSlaAnalytics,
            MedicalRequestsViewTeam, MedicalRequestsViewAll, MedicalRequestsExport, MedicalRequestsAssign, MedicalRequestsRespondClarification,
            ReportsView),
        Approver(ManningManager, "Manning Manager", "Approves cancellations after the HR Manager.", MedicalRequestsViewTeam, WorkforceView, CrewRecordsVerifyClearance),
        Approver(TeamLead, "Team Lead", "Receives first-level escalations.",
            MedicalRequestsResolveEscalation, MedicalRequestsViewTeam, MedicalRequestsAssign),
        Approver(OperationsHead, "Operations Head", "Receives third-level escalations.",
            MedicalRequestsResolveEscalation, MedicalRequestsViewSlaAnalytics,
            MedicalRequestsViewTeam, MedicalRequestsViewAll, MedicalRequestsExport, WorkforceView, CrewRecordsVerifyClearance,
            ReportsView),
        Approver(ClinicCoordinator, "Clinic Coordinator (internal)", "Maintains the clinics, and records a clinic's acknowledgement of a cancellation.",
            MedicalRequestsRecordExternalMessage, MedicalRequestsRespondClarification, ClinicsView, ClinicsManage),
    ];

    /// <summary>
    /// The request-action roles: the dashboard, the requests they are routed, the queue where they decide them and their
    /// communication, with what else the role needs.
    /// </summary>
    private static SystemRole Approver(string code, string name, string description, params string[] more) =>
        new(code, name, description, [DashboardView, MedicalRequestsView, MedicalRequestsViewApprovalsQueue, .. Discusses, .. more]);

    public static SystemRole? Find(string code) =>
        All.FirstOrDefault(r => string.Equals(r.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));
}

public sealed record SystemRole(string Code, string Name, string Description, IReadOnlyList<string> Permissions);
