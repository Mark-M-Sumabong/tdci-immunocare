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
    // the view permissions, and the three that receive escalations may resolve them: deciding a step needs the step's
    // role, not a permission. Nobody is given them by the seed.
    public const string HrManager = "HR-MANAGER";
    public const string ManningManager = "MANNING-MANAGER";
    public const string TeamLead = "TEAM-LEAD";
    public const string OperationsHead = "OPERATIONS-HEAD";
    public const string ClinicCoordinator = "CLINIC-COORDINATOR";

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
                CrewRecordsView, CrewRecordsEdit,
                ClinicsView,
                PemeView, PemeManage,
                WorkforceView,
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
                ClinicsView,
                PemeView,
                WorkforceView,
                ReportsView,
            ]),
        new(
            Viewer,
            "Viewer",
            "Read-only overview: the dashboard and reports.",
            [DashboardView, ReportsView]),
        Approver(HrManager, "HR Manager", "Approves request changes and cancellations, and receives escalations.", MedicalRequestsResolveEscalation),
        Approver(ManningManager, "Manning Manager", "Approves cancellations after the HR Manager."),
        Approver(TeamLead, "Team Lead", "Receives first-level escalations.", MedicalRequestsResolveEscalation),
        Approver(OperationsHead, "Operations Head", "Receives third-level escalations.", MedicalRequestsResolveEscalation),
        Approver(ClinicCoordinator, "Clinic Coordinator (internal)", "Records the clinic's acknowledgement of a cancellation."),
    ];

    /// <summary>The request-action roles: the dashboard and the requests they are routed, with what else the role needs.</summary>
    private static SystemRole Approver(string code, string name, string description, params string[] more) =>
        new(code, name, description, [DashboardView, MedicalRequestsView, .. more]);

    public static SystemRole? Find(string code) =>
        All.FirstOrDefault(r => string.Equals(r.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));
}

public sealed record SystemRole(string Code, string Name, string Description, IReadOnlyList<string> Permissions);
