namespace ImmunoCare.Application.Auditing;

/// <summary>Names of access events. Stored in the database: never rename one, add a new name instead.</summary>
public static class AccessEvents
{
    public const string SignInSucceeded = "sign-in.succeeded";

    /// <summary>Wrong password, or an email without an account (then without user and client).</summary>
    public const string SignInFailed = "sign-in.failed";

    /// <summary>Correct password, but the account is locked or inactive (see Detail).</summary>
    public const string SignInRefused = "sign-in.refused";

    /// <summary>The fifth wrong password in a row locked the account.</summary>
    public const string AccountLocked = "account.locked";

    public const string SignedOut = "sign-out";

    /// <summary>The dashboard was shown; SubjectIds are the crew members named on it.</summary>
    public const string DashboardViewed = "dashboard.viewed";

    /// <summary>The user list was shown; SubjectIds are the users listed.</summary>
    public const string UsersViewed = "users.viewed";

    /// <summary>The audit trail or access log was read (who looked at the logs is logged too).</summary>
    public const string AuditViewed = "audit.viewed";

    /// <summary>A signed-in user was refused an endpoint (403); Detail names the endpoint and the missing permission.</summary>
    public const string AccessDenied = "access.denied";

    /// <summary>The crew search of the medical request or medical record wizard ran; SubjectIds are the crew members returned (the search text is not logged).</summary>
    public const string CrewSearched = "crew.searched";

    /// <summary>A medical request (draft) was opened; SubjectIds is its crew member.</summary>
    public const string MedicalRequestViewed = "medical-request.viewed";

    /// <summary>A draft's attachment was shown in the browser (Step 4); SubjectIds is the crew member. The file name is never logged.</summary>
    public const string AttachmentViewed = "medical-request.attachment-viewed";

    /// <summary>A draft's attachment was downloaded (Step 4); SubjectIds is the crew member. The file name is never logged.</summary>
    public const string AttachmentDownloaded = "medical-request.attachment-downloaded";

    /// <summary>
    /// A submission was refused (Step 5): attestation missing, not ready, or the slot taken. Detail names the draft
    /// and the reason, e.g. "draft 1924: not-ready (required-documents)"; never names or file names.
    /// </summary>
    public const string SubmitRefused = "medical-request.submit-refused";

    /// <summary>
    /// A schedule confirmation or reschedule was refused by a rule (slot taken, limit reached, appointment started).
    /// Detail names the request and the code, e.g. "request 1949: reschedule refused, reschedule-limit"; never names.
    /// </summary>
    public const string ScheduleRefused = "medical-request.schedule-refused";

    /// <summary>
    /// A document was uploaded to a submitted request (S6); SubjectIds is the crew member. Detail names the request
    /// and the attachment ids; the file name is never logged.
    /// </summary>
    public const string DocumentUploaded = "medical-request.document-uploaded";

    /// <summary>
    /// A check-in was refused by a rule (before the appointment day, M3). Detail names the request and the code, e.g.
    /// "request 1949: check-in refused, before-appointment"; never names.
    /// </summary>
    public const string ExaminationRefused = "medical-request.examination-refused";

    /// <summary>
    /// A clinical document was asked for without <c>medical-requests.view-clinical-documents</c> (M6); SubjectIds is
    /// the crew member. Detail names the request and the attachment ids; the file name is never logged.
    /// </summary>
    public const string ClinicalDocumentRefused = "medical-request.clinical-document-refused";

    /// <summary>
    /// An answer held a request's per-test results or its restriction summary (R3); SubjectIds is the crew member.
    /// Logged on every such answer, whatever the view window. Detail names the request only, never a result.
    /// </summary>
    public const string ClinicalResultsRead = "medical-request.clinical-results-read";

    /// <summary>
    /// The Cost &amp; Coverage tab was sent (medical-request-cost-tab.md, Q-M3-1); SubjectIds is the crew member. Logged on
    /// every answer, whatever the view window, as costs are financial data. Detail names the request only, never an amount.
    /// </summary>
    public const string CostViewed = "medical-request.cost-viewed";

    /// <summary>
    /// Recording or correcting results was refused by a rule (wrong status, unfinished tests). Detail names the
    /// request and the code, e.g. "request 1949: results refused, tests-unfinished"; never a result or a name.
    /// </summary>
    public const string ResultsRefused = "medical-request.results-refused";

    /// <summary>
    /// A command was refused because the request is closed (section 13, F2): Completed, Rejected or Cancelled. Detail
    /// names the request and the command, e.g. "request 1949: check-in refused, request-closed".
    /// </summary>
    public const string ClosedChangeRefused = "medical-request.closed-change-refused";

    /// <summary>
    /// Finalizing was refused by a rule (wrong status, pending outcome, missing documents). Detail names the request
    /// and the code, e.g. "request 1949: finalize refused, final-documents-missing"; never a result or a name.
    /// </summary>
    public const string FinalizeRefused = "medical-request.finalize-refused";

    /// <summary>
    /// A page of the My Requests list was shown (medical-request-list.md, L8). SubjectIds are the crew members on the
    /// page; Detail names the scope, tab and page, e.g. "mine, all, page 1: 3 requests". The search text is never logged.
    /// </summary>
    public const string RequestsListed = "medical-requests.listed";

    /// <summary>
    /// The Team Requests list was exported as a file (medical-request-tracking.md, decision 9); written before the file is
    /// sent. SubjectIds are the crew members in it; Detail names the scope, the filters and the number of rows, e.g.
    /// "export, scope team, status in-progress, search: yes: 12 requests". The search text is never logged.
    /// </summary>
    public const string RequestsExported = "medical-requests.exported";

    /// <summary>
    /// Several requests were approved or rejected in one action (medical-request-actions.md, Part 3, decision 4), after
    /// each one's own decision was recorded. Detail has the action and its counts, e.g.
    /// "bulk approve: 3 decided, 1 skipped, 0 failed"; never the reason.
    /// </summary>
    public const string ApprovalsBulkDecided = "approvals.bulk-decided";

    /// <summary>
    /// A page of the Crew Medical Records list was shown (crew-medical-records.md, decision 5). SubjectIds are the crew
    /// members on it; the search text is never logged.
    /// </summary>
    public const string CrewRecordsListed = "crew-records.listed";

    /// <summary>A crew member's record was shown at status level; Detail names the tab.</summary>
    public const string CrewRecordViewed = "crew-record.viewed";

    /// <summary>The same, with clinical fields.</summary>
    public const string CrewRecordClinicalViewed = "crew-record.clinical-viewed";

    /// <summary>A file of a crew record was opened; written before it is sent. Detail has its id, e.g. "certificate 12"; never its name.</summary>
    public const string CrewRecordFileViewed = "crew-record.file-viewed";

    /// <summary>The same, saved as a file.</summary>
    public const string CrewRecordFileDownloaded = "crew-record.file-downloaded";

    /// <summary>
    /// The Crew Medical Records list was exported as a file (crew-medical-records.md, decision 12); written before it is
    /// sent. SubjectIds are the crew members in it. Detail names the filters used, never their values: beside those ids
    /// they would tell a medical status.
    /// </summary>
    public const string CrewRecordsExported = "crew-records.exported";

    /// <summary>The compliance report was made: figures only. Detail has its period.</summary>
    public const string CrewRecordsReportExported = "crew-records.report-exported";

    /// <summary>
    /// The Compliance Report was saved as a file (crew-medical-records.md, H2); written before it is sent. SubjectIds are
    /// the crew members named in it. Detail names the filters used, never their values.
    /// </summary>
    public const string ComplianceReportExported = "compliance-report.exported";

    /// <summary>The Compliance Report was shared with users; Detail has their ids.</summary>
    public const string ComplianceReportShared = "compliance-report.shared";

    /// <summary>A record update was opened, with its values before and after; Detail has its id.</summary>
    public const string RecordUpdateViewed = "record-update.viewed";

    /// <summary>
    /// A medical summary was previewed, generated, opened, saved as PDF or shared (crew-medical-records.md, E4). Detail tells
    /// the summary's id and whether it had clinical content; the file's entry is written before it is sent.
    /// </summary>
    public const string MedicalSummaryPreviewed = "medical-summary.previewed";

    public const string MedicalSummaryGenerated = "medical-summary.generated";

    public const string MedicalSummaryViewed = "medical-summary.viewed";

    public const string MedicalSummaryDownloaded = "medical-summary.downloaded";

    public const string MedicalSummaryShared = "medical-summary.shared";

    /// <summary>
    /// A deployment clearance was opened, issued, saved as PDF or verified (crew-medical-records.md, E6). Detail has its id,
    /// and for a verification the answer; the file's entry is written before it is sent.
    /// </summary>
    public const string DeploymentClearanceViewed = "deployment-clearance.viewed";

    public const string DeploymentClearanceIssued = "deployment-clearance.issued";

    public const string DeploymentClearanceDownloaded = "deployment-clearance.downloaded";

    public const string DeploymentClearanceVerified = "deployment-clearance.verified";

    /// <summary>A number and code that don't match anything, or one try too many. Neither is logged.</summary>
    public const string DeploymentClearanceVerifyFailed = "deployment-clearance.verify-failed";

    /// <summary>A crew record command was refused; Detail names the route and the missing permission.</summary>
    public const string CrewRecordRefused = "crew-record.refused";

    /// <summary>
    /// A page of the Workforce Readiness list was shown (workforce-readiness.md, section 4). SubjectIds are the crew members
    /// on it. Neither the search nor a filter's value is logged: beside those ids they would tell why someone isn't ready.
    /// </summary>
    public const string WorkforceListed = "workforce.listed";

    /// <summary>A crew member's readiness, blockers and certificate dates were shown.</summary>
    public const string WorkforceCrewViewed = "workforce.crew-viewed";

    /// <summary>A medical request was started for a crew member from Workforce Readiness.</summary>
    public const string WorkforceRequestStarted = "workforce.request-started";

    /// <summary>The readiness list was exported; written before the file is sent. Detail names the filters used, never their values.</summary>
    public const string WorkforceExported = "workforce.exported";

    /// <summary>A section of Reports &amp; Analytics was shown (reports-analytics.md, section 4). Detail is the section, its months and which filters were used.</summary>
    public const string ReportViewed = "reports.viewed";

    /// <summary>One of its tables was exported; written before the file is sent. Detail is as for <see cref="ReportViewed"/>, with the table.</summary>
    public const string ReportExported = "reports.exported";

    /// <summary>
    /// A page of the Certificates or the PEME list was shown (peme-certificates.md, section 4). SubjectIds are the crew members
    /// on it. Neither the search nor a filter's value is logged.
    /// </summary>
    public const string CertificatesListed = "peme.certificates-listed";

    public const string PemesListed = "peme.requests-listed";

    /// <summary>A crew member's certificates and renewals were shown.</summary>
    public const string CrewCertificatesViewed = "peme.crew-viewed";

    /// <summary>A medical request was started for a crew member's certificate.</summary>
    public const string CertificateRequestStarted = "peme.request-started";

    /// <summary>One of the two lists was exported; written before the file is sent. Detail names the filters used, never their values.</summary>
    public const string CertificatesExported = "peme.certificates-exported";

    public const string PemesExported = "peme.requests-exported";

    /// <summary>A clinic's page or panel was opened (clinic-management.md, section 4). Detail names the clinic by its id.</summary>
    public const string ClinicViewed = "clinics.viewed";

    /// <summary>A clinic's upcoming appointments were shown. SubjectIds are the crew members on the page.</summary>
    public const string ClinicAppointmentsListed = "clinics.appointments-listed";

    /// <summary>The clinic directory was exported; written before the file is sent. Detail names the filters used, never their values.</summary>
    public const string ClinicsExported = "clinics.exported";

    /// <summary>
    /// A Documents tab answer listed clinical or clearance documents the viewer may read (D7); SubjectIds is the crew
    /// member. Logged on every such answer, whatever the view window. Detail names the request and the attachment ids,
    /// e.g. "request 1949: attachments 33, 34"; never a file name.
    /// </summary>
    public const string ClinicalDocumentsListed = "medical-request.clinical-documents-listed";

    /// <summary>
    /// A request-creation document was verified (medical-request-detail.md, section 14.3); SubjectIds is the crew member.
    /// Detail names the request and the attachment, e.g. "request 1949, attachment 31"; never the note or the file name.
    /// </summary>
    public const string DocumentVerified = "medical-request.document-verified";

    /// <summary>
    /// A request-creation document was rejected; SubjectIds is the crew member. Detail names the request, the attachment
    /// and the reason code, e.g. "request 1949, attachment 31, reason illegible"; never the text or the file name.
    /// </summary>
    public const string DocumentRejected = "medical-request.document-rejected";

    /// <summary>
    /// A document was replaced by a new upload; SubjectIds is the crew member. Detail names the request and both
    /// attachments, e.g. "request 1949, attachment 31 replaced by 52"; never a file name.
    /// </summary>
    public const string DocumentReplaced = "medical-request.document-replaced";

    /// <summary>
    /// Whether a Conditional requirement applies was set by hand; SubjectIds is the crew member. Detail names the
    /// request, the requirement and the choice, e.g. "request 1949, requirement 84, applies"; never the reason.
    /// </summary>
    public const string RequirementApplicabilitySet = "medical-request.requirement-applicability-set";
}

/// <param name="Event">One of <see cref="AccessEvents"/>.</param>
/// <param name="UserId">Defaults to the signed-in user of the request.</param>
/// <param name="ClientId">Defaults to the request's client, else the user's client.</param>
/// <param name="SubjectType">Kind of records seen, e.g. "CrewMember".</param>
/// <param name="SubjectIds">Ids of the records seen.</param>
/// <param name="Detail">Short extra information; never personal data or secrets.</param>
/// <param name="Journal">
/// For a read of one medical request: its row in the request journal (medical-request-audit-communication.md, A1, E5),
/// written with the access entry, in the same independent write.
/// </param>
public sealed record AccessEntry(
    string Event,
    int? UserId = null,
    int? ClientId = null,
    string? SubjectType = null,
    IReadOnlyCollection<int>? SubjectIds = null,
    string? Detail = null,
    RequestEventDraft? Journal = null);

/// <summary>
/// Writes access events. Each call is written at once, outside any pending data change. When it fails the
/// caller fails too (fail closed): personal data is never shown without a record that it was shown.
/// </summary>
public interface IAccessLog
{
    Task RecordAsync(AccessEntry entry, CancellationToken cancellationToken);
}
