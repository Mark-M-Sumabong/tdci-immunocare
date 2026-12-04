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
                MedicalRequestsView, MedicalRequestsCreate, MedicalRequestsApprove,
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
                MedicalRequestsView, MedicalRequestsCreate,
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
    ];

    public static SystemRole? Find(string code) =>
        All.FirstOrDefault(r => string.Equals(r.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));
}

public sealed record SystemRole(string Code, string Name, string Description, IReadOnlyList<string> Permissions);
