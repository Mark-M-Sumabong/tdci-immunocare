namespace ImmunoCare.Application.Authorization;

/// <summary>
/// Everything a user can be allowed to do, one code per action. Permissions are fixed in code, because
/// the code is what checks them; roles (stored per client) group them. Module access is the module's
/// ".view" permission: without it the module is hidden in the menu and its API answers 403.
/// Codes are stored in the database: never rename one, add a new code instead.
/// </summary>
public static class Permissions
{
    public const string DashboardView = "dashboard.view";

    public const string MedicalRequestsView = "medical-requests.view";
    public const string MedicalRequestsCreate = "medical-requests.create";

    /// <summary>
    /// Submit a ready draft (Create Medical Request, Step 5). Section 14.10: at first only Administrator had it; the
    /// roles that create requests hold it since 2026-12-25: Medical and Crewing Officer.
    /// </summary>
    public const string MedicalRequestsSubmit = "medical-requests.submit";
    public const string MedicalRequestsApprove = "medical-requests.approve";

    /// <summary>
    /// Record the clinic's confirmation and reschedule its appointments (medical-request-detail.md, S2). Medical
    /// and Crewing Officer.
    /// </summary>
    public const string MedicalRequestsSchedule = "medical-requests.schedule";

    /// <summary>Upload documents to a submitted request after approval (S2, S6). Medical and Crewing Officer.</summary>
    public const string MedicalRequestsUploadDocuments = "medical-requests.upload-documents";

    /// <summary>
    /// Record the crew member's check-in and each procedure's progress at the clinic (medical-request-detail.md, M2).
    /// Medical and Crewing Officer.
    /// </summary>
    public const string MedicalRequestsTrackExamination = "medical-requests.track-examination";

    /// <summary>
    /// Read clinical documents, such as the clinic's reports (M6), and the per-test results and restriction details
    /// (Results &amp; Clearance, R3). Without it the documents are listed by type and date only and the results are
    /// left out of the responses. Medical Officer only.
    /// </summary>
    public const string MedicalRequestsViewClinicalDocuments = "medical-requests.view-clinical-documents";

    /// <summary>
    /// Record the examination's results and the clearance, and correct them (medical-request-detail.md, R2, R7).
    /// Medical Officer only.
    /// </summary>
    public const string MedicalRequestsRecordResults = "medical-requests.record-results";

    /// <summary>
    /// See the overall medical result, the clearance, its validity and the clearance certificate (R3). Without it the
    /// outcome is left out of the responses. Medical and Crewing Officer.
    /// </summary>
    public const string MedicalRequestsViewClearance = "medical-requests.view-clearance";

    /// <summary>
    /// Finalize a Results &amp; Clearance request and release the crew member to deployment (section 13, F8). The
    /// command also needs the outcome (view-clearance or clinical access). Medical and Crewing Officer.
    /// </summary>
    public const string MedicalRequestsFinalize = "medical-requests.finalize";

    /// <summary>
    /// Verify or reject a request's submitted documents and decide whether a Conditional requirement applies
    /// (medical-request-document-verification.md, D3). Never on one's own upload. Medical Officer only.
    /// </summary>
    public const string MedicalRequestsVerifyDocuments = "medical-requests.verify-documents";

    /// <summary>
    /// See the company's SLA performance on a request's SLA &amp; Performance tab: the trend, the year to date and the
    /// related averages (medical-request-sla-tab.md, S9). Aggregates of the session's client only.
    /// Medical Officer, HR Manager and Operations Head.
    /// </summary>
    public const string MedicalRequestsViewSlaAnalytics = "medical-requests.view-sla-analytics";

    /// <summary>
    /// See a request's cost and coverage: amounts, policy limits and (Part B) settlement (medical-request-cost-tab.md, C6).
    /// Without it the Cost &amp; Coverage tab is hidden and no response carries cost fields. Crewing Officer and HR Manager.
    /// </summary>
    public const string MedicalRequestsViewCost = "medical-requests.view-cost";

    /// <summary>
    /// See a request's Audit Trail tab: its activity journal, versions and the integrity result
    /// (medical-request-audit-communication.md, A5). Replaces <see cref="AuditView"/> for the tab. Medical Officer and HR Manager (IM-232).
    /// </summary>
    public const string MedicalRequestsViewAuditTrail = "medical-requests.view-audit-trail";

    /// <summary>
    /// See who viewed and downloaded a request: the Audit Trail's access log and its Access rows (A5). Who looked at a
    /// medical request is itself sensitive. Granted to no role but Administrator, on purpose (IM-232).
    /// </summary>
    public const string MedicalRequestsViewAccessLog = "medical-requests.view-access-log";

    /// <summary>
    /// See a request's Notes &amp; Communication tab: its threads, messages, notes and mentions
    /// (medical-request-audit-communication.md, B8). Every role that works on or decides requests (IM-232).
    /// </summary>
    public const string MedicalRequestsViewCommunication = "medical-requests.view-communication";

    /// <summary>Start threads, post, and edit or retract one's own messages (B8). As view-communication.</summary>
    public const string MedicalRequestsPostMessage = "medical-requests.post-message";

    /// <summary>Record a clinic contact's or crew member's message on their behalf (B8). Medical and Crewing Officer, Clinic Coordinator.</summary>
    public const string MedicalRequestsRecordExternalMessage = "medical-requests.record-external-message";

    /// <summary>Create, edit and complete key notes, actions and decisions (B8). Medical and Crewing Officer, HR Manager.</summary>
    public const string MedicalRequestsManageNoteItems = "medical-requests.manage-note-items";

    /// <summary>Send Update to Crew, Notify Approver and Broadcast to Team (B6, B8). Medical and Crewing Officer.</summary>
    public const string MedicalRequestsSendExternalUpdate = "medical-requests.send-external-update";

    // Request actions (medical-request-actions.md, Part 2). Deciding an approval step needs none of
    // these: the step's role (or name) and medical-requests.view.

    /// <summary>Edit a request after approval, including changes that need approval (decision 5). Medical and Crewing Officer.</summary>
    public const string MedicalRequestsEdit = "medical-requests.edit";

    /// <summary>Ask for a reschedule, which waits for approval (decisions 7 and 8).</summary>
    public const string MedicalRequestsRequestReschedule = "medical-requests.request-reschedule";

    /// <summary>Raise an escalation (decisions 10 and 11).</summary>
    public const string MedicalRequestsEscalate = "medical-requests.escalate";

    /// <summary>Resolve an escalation; the user must also be one of its current recipients.</summary>
    public const string MedicalRequestsResolveEscalation = "medical-requests.resolve-escalation";

    /// <summary>Ask to cancel an approved request, which waits for approval (decisions 13 to 15).</summary>
    public const string MedicalRequestsCancel = "medical-requests.cancel";

    /// <summary>Ask to reopen a cancelled request (decision 16).</summary>
    public const string MedicalRequestsReopen = "medical-requests.reopen";

    /// <summary>Withdraw someone else's change request (one's own can always be withdrawn). Administrator only, on purpose.</summary>
    public const string MedicalRequestsWithdrawChangeRequest = "medical-requests.withdraw-change-request";

    // Team Requests (medical-request-tracking.md, decision 10). The first two widen which requests a user can read, never
    // what they can do to them.

    /// <summary>The Team scope: read the requests of one's own requesting units. Every standard role that opens requests, except Clinic Coordinator.</summary>
    public const string MedicalRequestsViewTeam = "medical-requests.view-team";

    /// <summary>The All scope: read every submitted request of the company. Medical Officer, HR Manager and Operations Head.</summary>
    public const string MedicalRequestsViewAll = "medical-requests.view-all";

    /// <summary>Export the request list as CSV. Medical and Crewing Officer, HR Manager and Operations Head.</summary>
    public const string MedicalRequestsExport = "medical-requests.export";

    /// <summary>Assign, reassign and unassign a request's responsible person. Medical and Crewing Officer, HR Manager and Team Lead.</summary>
    public const string MedicalRequestsAssign = "medical-requests.assign";

    /// <summary>Send Reminder to Crew; also needs medical-requests.view-communication. Medical and Crewing Officer.</summary>
    public const string MedicalRequestsSendCrewReminder = "medical-requests.send-crew-reminder";

    /// <summary>Link a request to another one, and remove the link. Medical and Crewing Officer.</summary>
    public const string MedicalRequestsLink = "medical-requests.link";

    // Approvals queue (medical-request-actions.md, Part 3, decision 11). Both only add screens and shortcuts: what may be
    // decided is still medical-requests.approve, or the step's role.

    /// <summary>The Approvals queue: its tabs, tiles and preview. Medical Officer and the five request-action roles.</summary>
    public const string MedicalRequestsViewApprovalsQueue = "medical-requests.view-approvals-queue";

    /// <summary>Approve or reject several requests at once; also needs medical-requests.approve. Medical Officer.</summary>
    public const string MedicalRequestsBulkApprove = "medical-requests.bulk-approve";

    /// <summary>
    /// Answer a clarification, as the requester or someone it was sent to (decision 5). Medical and Crewing Officer, HR
    /// Manager and Clinic Coordinator.
    /// </summary>
    public const string MedicalRequestsRespondClarification = "medical-requests.respond-clarification";

    public const string CrewRecordsView = "crew-records.view";
    public const string CrewRecordsEdit = "crew-records.edit";

    /// <summary>
    /// Medical history, examinations, restrictions, clinical files and a certificate's number, issuer and outcome
    /// (crew-medical-records.md, decision 5). Its own permission: a request's clinical access doesn't open a person's whole
    /// history. Medical Officer only, like the next two.
    /// </summary>
    public const string CrewRecordsViewClinical = "crew-records.view-clinical";

    /// <summary>Ask for a crew member's record to be updated (decision 11).</summary>
    public const string CrewRecordsRequestUpdate = "crew-records.request-update";

    /// <summary>Export the list, the compliance report and a crew member's medical summary (decision 12).</summary>
    public const string CrewRecordsExport = "crew-records.export";

    /// <summary>
    /// Upload Certificate without <see cref="CrewRecordsEdit"/> (crew-medical-records.md, E1 and E10): file new certificates,
    /// nothing else. Also needs view and view-clinical.
    /// </summary>
    public const string CrewRecordsUploadCertificate = "crew-records.upload-certificate";

    /// <summary>
    /// Apply a record update without an approval (crew-medical-records.md, E2 and E10), unless it changes the fitness
    /// outcome, the restrictions or the exam date. Also needs view, view-clinical and request-update. Administrator only
    /// until its grant is approved.
    /// </summary>
    public const string CrewRecordsApplyUpdate = "crew-records.apply-update";

    /// <summary>
    /// Generate Medical Summary, its PDF and the user's templates (crew-medical-records.md, E4 and E10). Also needs view;
    /// what it contains follows view-clinical.
    /// </summary>
    public const string CrewRecordsGenerateSummary = "crew-records.generate-summary";

    /// <summary>Share a medical summary with other users who can view records. Also needs view.</summary>
    public const string CrewRecordsShareSummary = "crew-records.share-summary";

    /// <summary>
    /// Prepare, submit, issue and announce a deployment clearance (crew-medical-records.md, E6 and E10). Also needs view and
    /// view-clinical, because of the restrictions.
    /// </summary>
    public const string CrewRecordsCreateClearance = "crew-records.create-clearance";

    /// <summary>
    /// Be chosen to approve a deployment clearance, and decide those one was chosen for. Also needs view and view-clinical,
    /// and a title.
    /// </summary>
    public const string CrewRecordsApproveClearance = "crew-records.approve-clearance";

    /// <summary>Revoke an issued deployment clearance. Also needs view.</summary>
    public const string CrewRecordsRevokeClearance = "crew-records.revoke-clearance";

    /// <summary>
    /// Check a clearance or summary by its number and code, and hear about issued clearances. Needs nothing else, and opens
    /// nothing else.
    /// </summary>
    public const string CrewRecordsVerifyClearance = "crew-records.verify-clearance";

    /// <summary>Open the Compliance Report (crew-medical-records.md, H10). Also needs <see cref="CrewRecordsView"/>, like the next two.</summary>
    public const string CrewRecordsViewCompliance = "crew-records.view-compliance";

    /// <summary>Save the Compliance Report as a file. Also needs <see cref="CrewRecordsViewCompliance"/>.</summary>
    public const string CrewRecordsExportCompliance = "crew-records.export-compliance";

    /// <summary>Schedule a review and choose its reviewers.</summary>
    public const string CrewRecordsScheduleReview = "crew-records.schedule-review";

    public const string ClinicsView = "clinics.view";
    public const string ClinicsManage = "clinics.manage";

    public const string PemeView = "peme.view";
    public const string PemeManage = "peme.manage";

    /// <summary>Export the certificate and PEME lists (peme-certificates.md, Q6). Medical Officer and Crewing Officer.</summary>
    public const string PemeExport = "peme.export";

    public const string WorkforceView = "workforce.view";

    /// <summary>Export the readiness list (workforce-readiness.md, Q5). Medical Officer and Crewing Officer.</summary>
    public const string WorkforceExport = "workforce.export";

    /// <summary>
    /// Reports &amp; Analytics: totals per month, without names (reports-analytics.md). Clinics and SLA figures also need
    /// <see cref="MedicalRequestsViewSlaAnalytics"/>, amounts <see cref="MedicalRequestsViewCost"/>.
    /// </summary>
    public const string ReportsView = "reports.view";

    /// <summary>Settings &amp; Administration: users, their roles, activation and unlocking.</summary>
    public const string UsersManage = "users.manage";

    /// <summary>Settings &amp; Administration: the audit trail (changes) and the access log (sign-ins, reads).</summary>
    public const string AuditView = "audit.view";

    /// <summary>Run the audit journal's integrity check on demand (medical-request-audit-communication.md, A4). Granted to no role.</summary>
    public const string AuditVerifyIntegrity = "audit.verify-integrity";

    /// <summary>Every permission with a description for administrators, in menu order.</summary>
    public static readonly IReadOnlyList<PermissionInfo> All =
    [
        new(DashboardView, "Dashboard", "View the dashboard"),
        new(MedicalRequestsView, "Medical Requests", "View medical requests"),
        new(MedicalRequestsCreate, "Medical Requests", "Create medical requests"),
        new(MedicalRequestsSubmit, "Medical Requests", "Submit medical requests"),
        new(MedicalRequestsApprove, "Medical Requests", "Approve or reject medical requests"),
        new(MedicalRequestsSchedule, "Medical Requests", "Confirm and reschedule clinic appointments"),
        new(MedicalRequestsUploadDocuments, "Medical Requests", "Upload documents to a submitted request"),
        new(MedicalRequestsTrackExamination, "Medical Requests", "Record check-in and examination progress"),
        new(MedicalRequestsViewClinicalDocuments, "Medical Requests", "View clinical documents and results"),
        new(MedicalRequestsRecordResults, "Medical Requests", "Record examination results and clearance"),
        new(MedicalRequestsViewClearance, "Medical Requests", "View medical clearance"),
        new(MedicalRequestsFinalize, "Medical Requests", "Finalize and release requests to deployment"),
        new(MedicalRequestsVerifyDocuments, "Medical Requests", "Verify or reject submitted documents"),
        new(MedicalRequestsViewSlaAnalytics, "Medical Requests", "View company SLA performance"),
        new(MedicalRequestsViewCost, "Medical Requests", "View request cost and coverage"),
        new(MedicalRequestsViewAuditTrail, "Medical Requests", "View a request's audit trail"),
        new(MedicalRequestsViewAccessLog, "Medical Requests", "View who viewed and downloaded a request"),
        new(MedicalRequestsViewCommunication, "Medical Requests", "View a request's notes and communication"),
        new(MedicalRequestsPostMessage, "Medical Requests", "Post messages about a request"),
        new(MedicalRequestsRecordExternalMessage, "Medical Requests", "Record messages from clinics and crew"),
        new(MedicalRequestsManageNoteItems, "Medical Requests", "Manage a request's notes, actions and decisions"),
        new(MedicalRequestsSendExternalUpdate, "Medical Requests", "Send updates to crew, approvers and the team"),
        new(MedicalRequestsEdit, "Medical Requests", "Edit requests after approval"),
        new(MedicalRequestsRequestReschedule, "Medical Requests", "Ask for a reschedule"),
        new(MedicalRequestsEscalate, "Medical Requests", "Escalate a request"),
        new(MedicalRequestsResolveEscalation, "Medical Requests", "Resolve escalations sent to you"),
        new(MedicalRequestsCancel, "Medical Requests", "Ask to cancel an approved request"),
        new(MedicalRequestsReopen, "Medical Requests", "Ask to reopen a cancelled request"),
        new(MedicalRequestsWithdrawChangeRequest, "Medical Requests", "Withdraw other people's change requests"),
        new(MedicalRequestsViewTeam, "Medical Requests", "View the requests of your team"),
        new(MedicalRequestsViewAll, "Medical Requests", "View all of the company's requests"),
        new(MedicalRequestsExport, "Medical Requests", "Export the request list"),
        new(MedicalRequestsAssign, "Medical Requests", "Assign requests to a responsible person"),
        new(MedicalRequestsSendCrewReminder, "Medical Requests", "Send reminders to crew"),
        new(MedicalRequestsLink, "Medical Requests", "Link requests to each other"),
        new(MedicalRequestsViewApprovalsQueue, "Medical Requests", "View the approvals queue"),
        new(MedicalRequestsBulkApprove, "Medical Requests", "Approve or reject several requests at once"),
        new(MedicalRequestsRespondClarification, "Medical Requests", "Answer clarifications about requests"),
        new(CrewRecordsView, "Crew Medical Records", "View crew medical records"),
        new(CrewRecordsEdit, "Crew Medical Records", "Edit crew medical records"),
        new(CrewRecordsViewClinical, "Crew Medical Records", "View medical history, examinations and clinical files"),
        new(CrewRecordsRequestUpdate, "Crew Medical Records", "Ask for a crew medical record to be updated"),
        new(CrewRecordsExport, "Crew Medical Records", "Export crew medical records and reports"),
        new(CrewRecordsUploadCertificate, "Crew Medical Records", "Upload medical certificates to crew records"),
        new(CrewRecordsApplyUpdate, "Crew Medical Records", "Apply crew medical record updates without an approval"),
        new(CrewRecordsGenerateSummary, "Crew Medical Records", "Generate medical summaries"),
        new(CrewRecordsShareSummary, "Crew Medical Records", "Share medical summaries with other users"),
        new(CrewRecordsCreateClearance, "Crew Medical Records", "Create and issue deployment clearances"),
        new(CrewRecordsApproveClearance, "Crew Medical Records", "Approve deployment clearances"),
        new(CrewRecordsRevokeClearance, "Crew Medical Records", "Revoke deployment clearances"),
        new(CrewRecordsVerifyClearance, "Crew Medical Records", "Verify deployment clearances and medical summaries"),
        new(CrewRecordsViewCompliance, "Crew Medical Records", "View the compliance report"),
        new(CrewRecordsExportCompliance, "Crew Medical Records", "Export the compliance report"),
        new(CrewRecordsScheduleReview, "Crew Medical Records", "Schedule compliance reviews"),
        new(ClinicsView, "Clinic Management", "View clinics and contracts"),
        new(ClinicsManage, "Clinic Management", "Add and edit clinics and contracts"),
        new(PemeView, "PEME & Certificates", "View PEME progress and certificates"),
        new(PemeManage, "PEME & Certificates", "View the certificate rules"),
        new(PemeExport, "PEME & Certificates", "Export certificates and PEME progress"),
        new(WorkforceView, "Workforce Readiness", "View workforce readiness"),
        new(WorkforceExport, "Workforce Readiness", "Export workforce readiness"),
        new(ReportsView, "Reports & Analytics", "View reports and analytics"),
        new(UsersManage, "Settings & Administration", "Manage users and their roles"),
        new(AuditView, "Settings & Administration", "View the audit trail and access log"),
        new(AuditVerifyIntegrity, "Settings & Administration", "Verify the audit trail's integrity"),
    ];

    private static readonly HashSet<string> Codes = All.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);

    public static bool IsKnown(string code) => Codes.Contains(code);
}

/// <param name="Code">Stored and checked value, e.g. "dashboard.view".</param>
/// <param name="Module">The menu module the permission belongs to.</param>
/// <param name="Description">What it allows, for administrators.</param>
public sealed record PermissionInfo(string Code, string Module, string Description);
