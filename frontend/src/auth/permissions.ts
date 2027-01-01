/**
 * Permission codes, the same as the backend's Permissions.cs. The API enforces them; the frontend only
 * uses them to show what the user can use (menu, shortcuts, buttons). Hiding is convenience, not security.
 */
export const Permission = {
  DashboardView: 'dashboard.view',
  MedicalRequestsView: 'medical-requests.view',
  MedicalRequestsCreate: 'medical-requests.create',
  /** Step 5: submit a draft (section 14.10). */
  MedicalRequestsSubmit: 'medical-requests.submit',
  MedicalRequestsApprove: 'medical-requests.approve',
  /** The Approvals queue, and deciding several requests at once (medical-request-actions.md, Part 3, decision 11). */
  MedicalRequestsViewApprovalsQueue: 'medical-requests.view-approvals-queue',
  MedicalRequestsBulkApprove: 'medical-requests.bulk-approve',
  /** Team Requests' Team and All tabs, and its export (medical-request-tracking.md, decision 10). */
  MedicalRequestsViewTeam: 'medical-requests.view-team',
  MedicalRequestsViewAll: 'medical-requests.view-all',
  MedicalRequestsExport: 'medical-requests.export',
  CrewRecordsView: 'crew-records.view',
  CrewRecordsEdit: 'crew-records.edit',
  CrewRecordsViewClinical: 'crew-records.view-clinical',
  /** Request Record Update, and the exports and report (crew-medical-records.md, decision 5). */
  CrewRecordsRequestUpdate: 'crew-records.request-update',
  CrewRecordsExport: 'crew-records.export',
  /** Upload Certificate without the right to edit (crew-medical-records.md, E1). */
  CrewRecordsUploadCertificate: 'crew-records.upload-certificate',
  /** Medical summaries (crew-medical-records.md, E10). */
  CrewRecordsGenerateSummary: 'crew-records.generate-summary',
  CrewRecordsShareSummary: 'crew-records.share-summary',
  /** Deployment clearances (crew-medical-records.md, E6). */
  CrewRecordsCreateClearance: 'crew-records.create-clearance',
  CrewRecordsApproveClearance: 'crew-records.approve-clearance',
  CrewRecordsRevokeClearance: 'crew-records.revoke-clearance',
  CrewRecordsVerifyClearance: 'crew-records.verify-clearance',
  /** The Compliance Report, its files, and planning its reviews. */
  CrewRecordsViewCompliance: 'crew-records.view-compliance',
  CrewRecordsExportCompliance: 'crew-records.export-compliance',
  CrewRecordsScheduleReview: 'crew-records.schedule-review',
  /** Every amount, and that a clinic has no price. */
  MedicalRequestsViewCost: 'medical-requests.view-cost',
  ClinicsView: 'clinics.view',
  ClinicsManage: 'clinics.manage',
  PemeView: 'peme.view',
  PemeManage: 'peme.manage',
  PemeExport: 'peme.export',
  WorkforceView: 'workforce.view',
  WorkforceExport: 'workforce.export',
  ReportsView: 'reports.view',
  UsersManage: 'users.manage',
  AuditView: 'audit.view',
  /** The Audit Trail tab's Access Log (medical-request-detail.md, section 18). */
  MedicalRequestsViewAccessLog: 'medical-requests.view-access-log',
  /** "Verify now" on the Audit Trail tab's integrity card (section 18.1). */
  AuditVerifyIntegrity: 'audit.verify-integrity',
  /** Clinical documents, and Clinical threads of the Notes & Communication tab (B3). */
  MedicalRequestsViewClearance: 'medical-requests.view-clearance',
  MedicalRequestsViewClinicalDocuments: 'medical-requests.view-clinical-documents',
  /** The Notes & Communication tab (medical-request-detail.md, section 19; B8). */
  MedicalRequestsViewCommunication: 'medical-requests.view-communication',
  /** New threads, posting, editing and retracting one's own messages. */
  MedicalRequestsPostMessage: 'medical-requests.post-message',
  /** Recording a message received from a clinic contact or the crew member. */
  MedicalRequestsRecordExternalMessage: 'medical-requests.record-external-message',
  /** Notes, actions and decisions. */
  MedicalRequestsManageNoteItems: 'medical-requests.manage-note-items',
  /** Send Update to Crew, Notify Approver, Broadcast to Team. */
  MedicalRequestsSendExternalUpdate: 'medical-requests.send-external-update',
} as const

export type PermissionCode = (typeof Permission)[keyof typeof Permission]

/** Whether the signed-in user's access token carries the permission. */
export function hasPermission(permissions: readonly string[], permission: PermissionCode): boolean {
  return permissions.includes(permission)
}
