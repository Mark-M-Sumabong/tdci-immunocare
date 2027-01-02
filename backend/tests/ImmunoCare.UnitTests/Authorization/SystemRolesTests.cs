using System.Text.RegularExpressions;
using ImmunoCare.Application.Authorization;

namespace ImmunoCare.UnitTests.Authorization;

public sealed partial class SystemRolesTests
{
    // Same patterns as the database check constraints CK_Roles_Code and CK_RolePermissions_Permission.
    [GeneratedRegex("^[A-Z0-9][A-Z0-9-]*$")]
    private static partial Regex RoleCode();

    [GeneratedRegex(@"^[a-z][a-z-]*\.[a-z][a-z-]*$")]
    private static partial Regex PermissionCode();

    [Fact]
    public void PermissionCodes_AreUniqueAndFitTheDatabaseRule()
    {
        var codes = Permissions.All.Select(p => p.Code).ToList();

        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, code => Assert.Matches(PermissionCode(), code));
    }

    [Fact]
    public void RoleCodes_AreUniqueAndFitTheDatabaseRule()
    {
        var codes = SystemRoles.All.Select(r => r.Code).ToList();

        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, code => Assert.Matches(RoleCode(), code));
    }

    [Fact]
    public void SystemRoles_GrantOnlyKnownPermissions_WithoutDuplicates()
    {
        foreach (var role in SystemRoles.All)
        {
            Assert.All(role.Permissions, p => Assert.True(Permissions.IsKnown(p), $"{role.Code}: unknown permission {p}"));
            Assert.Equal(role.Permissions.Count, role.Permissions.Distinct().Count());
        }
    }

    [Fact]
    public void Administrator_HasEveryPermission()
    {
        var administrator = SystemRoles.Find(SystemRoles.Administrator)!;

        Assert.Equal(Permissions.All.Select(p => p.Code).Order(), administrator.Permissions.Order());
    }

    [Fact]
    public void OnlyTheAdministrator_ManagesUsers()
    {
        var managers = SystemRoles.All.Where(r => r.Permissions.Contains(Permissions.UsersManage)).Select(r => r.Code);

        Assert.Equal([SystemRoles.Administrator], managers);
    }

    [Fact]
    public void CrewMedicalRecords_AreLimitedToMedicalRoles()
    {
        // Sensitive personal information (Data Privacy Act): only roles doing medical work see the records.
        var readers = SystemRoles.All.Where(r => r.Permissions.Contains(Permissions.CrewRecordsView)).Select(r => r.Code).Order();

        Assert.Equal([SystemRoles.Administrator, SystemRoles.MedicalOfficer], readers);
    }

    [Fact]
    public void WhoCreatesRequests_MayEscalateAndAskToRescheduleCancelAndReopen_AndEveryLevelsRecipient_MayResolve()
    {
        Assert.Equal(Holders(Permissions.MedicalRequestsCreate), Holders(Permissions.MedicalRequestsEscalate));
        Assert.Equal(Holders(Permissions.MedicalRequestsCreate), Holders(Permissions.MedicalRequestsRequestReschedule));
        Assert.Equal(Holders(Permissions.MedicalRequestsCreate), Holders(Permissions.MedicalRequestsCancel));
        Assert.Equal(Holders(Permissions.MedicalRequestsCreate), Holders(Permissions.MedicalRequestsReopen));
        Assert.Equal(
            new[] { SystemRoles.Administrator, SystemRoles.HrManager, SystemRoles.OperationsHead, SystemRoles.TeamLead }.Order(),
            Holders(Permissions.MedicalRequestsResolveEscalation));
    }

    [Fact]
    public void EveryoneButTheViewer_DiscussesRequests_AndOnlyTheAdministrator_SeesWhoViewedThem()
    {
        // IM-232, approved 2026-12-25.
        var everyoneButViewer = SystemRoles.All.Select(r => r.Code).Where(c => c != SystemRoles.Viewer).Order().ToList();
        Assert.Equal(everyoneButViewer, Holders(Permissions.MedicalRequestsViewCommunication));
        Assert.Equal(everyoneButViewer, Holders(Permissions.MedicalRequestsPostMessage));
        AssertHolders(Permissions.MedicalRequestsManageNoteItems, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer, SystemRoles.HrManager);
        AssertHolders(Permissions.MedicalRequestsRecordExternalMessage, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer, SystemRoles.ClinicCoordinator);
        AssertHolders(Permissions.MedicalRequestsSendExternalUpdate, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer);
        AssertHolders(Permissions.MedicalRequestsViewAuditTrail, SystemRoles.MedicalOfficer, SystemRoles.HrManager);
        AssertHolders(Permissions.MedicalRequestsViewAccessLog);
        AssertHolders(Permissions.AuditVerifyIntegrity);
    }

    [Fact]
    public void WhoCreatesRequests_RunsThem_AndOnlyTheMedicalOfficer_DoesTheClinicalWork()
    {
        // The 22 grants approved 2026-12-25 (medical-request-lifecycle.md, section 2).
        string[] runs =
        [
            Permissions.MedicalRequestsSubmit, Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsUploadDocuments,
            Permissions.MedicalRequestsTrackExamination, Permissions.MedicalRequestsEdit, Permissions.MedicalRequestsViewClearance,
            Permissions.MedicalRequestsFinalize,
        ];
        Assert.All(runs, p => AssertHolders(p, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer));
        AssertHolders(Permissions.MedicalRequestsVerifyDocuments, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.MedicalRequestsRecordResults, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.MedicalRequestsViewClinicalDocuments, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.MedicalRequestsViewCost, SystemRoles.CrewingOfficer, SystemRoles.HrManager);
        AssertHolders(Permissions.MedicalRequestsViewSlaAnalytics, SystemRoles.MedicalOfficer, SystemRoles.HrManager, SystemRoles.OperationsHead);
        AssertHolders(Permissions.MedicalRequestsWithdrawChangeRequest);
    }

    [Fact]
    public void WorkforceReadiness_IsSeenByWhoPlansDeployments_AndExportedByTwo()
    {
        // The 4 grants approved 2026-12-30 (workforce-readiness.md, Q5 and Q6).
        AssertHolders(Permissions.WorkforceView, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer, SystemRoles.ManningManager, SystemRoles.OperationsHead);
        AssertHolders(Permissions.WorkforceExport, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer);
        Assert.DoesNotContain(Permissions.CrewRecordsView, SystemRoles.Find(SystemRoles.CrewingOfficer)!.Permissions);
    }

    [Fact]
    public void Reports_AreForManagers_AndTheViewerGetsNoSlaOrCost()
    {
        // The 2 grants for the HR Manager and the Operations Head approved 2027-01-02 (reports-analytics.md, R-2).
        AssertHolders(Permissions.ReportsView, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer, SystemRoles.Viewer, SystemRoles.HrManager, SystemRoles.OperationsHead);
        Assert.Equal([Permissions.DashboardView, Permissions.ReportsView], SystemRoles.Find(SystemRoles.Viewer)!.Permissions);
    }

    [Fact]
    public void Clinics_AreMaintainedByTheClinicCoordinator_WhoDoesntSeePrices()
    {
        // The 2 grants approved 2027-01-01 (clinic-management.md, L-4 and Q2).
        AssertHolders(Permissions.ClinicsManage, SystemRoles.ClinicCoordinator);
        AssertHolders(Permissions.ClinicsView, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer, SystemRoles.ClinicCoordinator);
        Assert.DoesNotContain(Permissions.MedicalRequestsViewCost, SystemRoles.Find(SystemRoles.ClinicCoordinator)!.Permissions);
    }

    [Fact]
    public void PemeAndCertificates_AreExportedByTwo()
    {
        // The 2 grants approved 2026-12-30 (peme-certificates.md, Q6).
        AssertHolders(Permissions.PemeExport, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer);
        AssertHolders(Permissions.PemeView, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer);
        AssertHolders(Permissions.PemeManage, SystemRoles.MedicalOfficer);
    }

    [Fact]
    public void CrewRecordActions_AreTheMedicalOfficers_AndPlanningVerifiesClearances()
    {
        // The grants of crew-medical-records.md, E10. Applying an update without approval stays the Administrator's.
        AssertHolders(Permissions.CrewRecordsGenerateSummary, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.CrewRecordsShareSummary, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.CrewRecordsUploadCertificate, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.CrewRecordsApplyUpdate);
        // The 3 grants approved 2027-01-02 (H10).
        AssertHolders(Permissions.CrewRecordsViewCompliance, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.CrewRecordsExportCompliance, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.CrewRecordsScheduleReview, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.CrewRecordsCreateClearance, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.CrewRecordsApproveClearance, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.CrewRecordsRevokeClearance, SystemRoles.MedicalOfficer);
        AssertHolders(Permissions.CrewRecordsVerifyClearance, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer, SystemRoles.ManningManager, SystemRoles.OperationsHead);
    }

    [Fact]
    public void TeamRequests_AreReadByTheTeamsRoles_AndTheWholeCompanyByThree()
    {
        // The 21 grants approved 2026-12-26 (medical-request-tracking.md, decision 10).
        AssertHolders(Permissions.MedicalRequestsViewTeam, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer, SystemRoles.HrManager,
            SystemRoles.ManningManager, SystemRoles.TeamLead, SystemRoles.OperationsHead);
        AssertHolders(Permissions.MedicalRequestsViewAll, SystemRoles.MedicalOfficer, SystemRoles.HrManager, SystemRoles.OperationsHead);
        AssertHolders(Permissions.MedicalRequestsExport, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer, SystemRoles.HrManager, SystemRoles.OperationsHead);
        AssertHolders(Permissions.MedicalRequestsAssign, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer, SystemRoles.HrManager, SystemRoles.TeamLead);
        AssertHolders(Permissions.MedicalRequestsSendCrewReminder, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer);
        AssertHolders(Permissions.MedicalRequestsLink, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer);
    }

    [Fact]
    public void TheApprovalsQueue_IsForEveryoneWhoDecides_AndBulkForTheMedicalOfficer()
    {
        // The seven grants approved 2026-12-28 (medical-request-actions.md, Part 3, decision 11).
        AssertHolders(Permissions.MedicalRequestsViewApprovalsQueue, SystemRoles.MedicalOfficer, SystemRoles.HrManager, SystemRoles.ManningManager,
            SystemRoles.TeamLead, SystemRoles.OperationsHead, SystemRoles.ClinicCoordinator);
        AssertHolders(Permissions.MedicalRequestsBulkApprove, SystemRoles.MedicalOfficer);
    }

    [Fact]
    public void AnsweringAClarification_IsForTheFourApprovedRoles()
    {
        // The four grants approved 2026-12-28 (medical-request-actions.md, Part 3, decision 11).
        AssertHolders(Permissions.MedicalRequestsRespondClarification, SystemRoles.MedicalOfficer, SystemRoles.CrewingOfficer, SystemRoles.HrManager,
            SystemRoles.ClinicCoordinator);
    }

    private static void AssertHolders(string permission, params string[] besidesTheAdministrator) =>
        Assert.Equal(besidesTheAdministrator.Append(SystemRoles.Administrator).Order(), Holders(permission));

    private static IEnumerable<string> Holders(string permission) =>
        SystemRoles.All.Where(r => r.Permissions.Contains(permission)).Select(r => r.Code).Order();

    [Fact]
    public void EveryRole_CanOpenTheDashboard()
    {
        Assert.All(SystemRoles.All, role => Assert.Contains(Permissions.DashboardView, role.Permissions));
    }

    [Theory]
    [InlineData("administrator")]
    [InlineData(" Administrator ")]
    [InlineData("ADMINISTRATOR")]
    public void Find_IgnoresCaseAndSpaces(string code)
    {
        Assert.Equal(SystemRoles.Administrator, SystemRoles.Find(code)?.Code);
    }

    [Fact]
    public void Find_UnknownRole_IsNull()
    {
        Assert.Null(SystemRoles.Find("SUPERUSER"));
    }
}
