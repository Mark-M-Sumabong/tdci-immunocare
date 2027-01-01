import { hasPermission, Permission } from '../../../auth/permissions.ts'

/** What the hub offers. The API checks each again; clinical details follow its answers, not a permission read here. */
export type RecordRights = {
  /** Closes an update request. */
  edit: boolean
  /** Creates and updates records: they show clinical details, so it also needs the right to see those. */
  create: boolean
  /** Files certificates: the same clinical details, with the right to edit or only to upload. */
  upload: boolean
  requestUpdate: boolean
  /** Sees clinical details: the certificates' numbers, results and files. */
  clinical: boolean
  /** Prepares record updates: they show the current clinical values. Without this, Request Record Update asks a colleague. */
  startUpdate: boolean
  export: boolean
  /** Generates medical summaries; what is in them follows the viewer's access. */
  summary: boolean
  shareSummary: boolean
  /** Prepares deployment clearances: they show the restrictions, so it also needs clinical access. */
  createClearance: boolean
  /** Decides clearances as the chosen officer. */
  approveClearance: boolean
  verifyClearance: boolean
  /** Opens the Compliance Report. */
  viewCompliance: boolean
  exportCompliance: boolean
  scheduleReview: boolean
  viewRequests: boolean
  createRequest: boolean
}

export function recordRights(permissions: readonly string[]): RecordRights {
  const edit = hasPermission(permissions, Permission.CrewRecordsEdit)
  const clinical = hasPermission(permissions, Permission.CrewRecordsViewClinical)
  const requestUpdate = hasPermission(permissions, Permission.CrewRecordsRequestUpdate)
  return {
    edit,
    create: edit && clinical,
    upload: clinical && (edit || hasPermission(permissions, Permission.CrewRecordsUploadCertificate)),
    requestUpdate,
    clinical,
    startUpdate: clinical && requestUpdate,
    export: hasPermission(permissions, Permission.CrewRecordsExport),
    summary: hasPermission(permissions, Permission.CrewRecordsGenerateSummary),
    shareSummary: hasPermission(permissions, Permission.CrewRecordsShareSummary),
    createClearance: clinical && hasPermission(permissions, Permission.CrewRecordsCreateClearance),
    approveClearance: clinical && hasPermission(permissions, Permission.CrewRecordsApproveClearance),
    verifyClearance: hasPermission(permissions, Permission.CrewRecordsVerifyClearance),
    viewCompliance: hasPermission(permissions, Permission.CrewRecordsViewCompliance),
    exportCompliance: hasPermission(permissions, Permission.CrewRecordsExportCompliance),
    scheduleReview: hasPermission(permissions, Permission.CrewRecordsScheduleReview),
    viewRequests: hasPermission(permissions, Permission.MedicalRequestsView),
    createRequest: hasPermission(permissions, Permission.MedicalRequestsCreate),
  }
}
