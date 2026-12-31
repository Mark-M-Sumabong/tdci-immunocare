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
  export: boolean
  viewRequests: boolean
  createRequest: boolean
}

export function recordRights(permissions: readonly string[]): RecordRights {
  const edit = hasPermission(permissions, Permission.CrewRecordsEdit)
  const clinical = hasPermission(permissions, Permission.CrewRecordsViewClinical)
  return {
    edit,
    create: edit && clinical,
    upload: clinical && (edit || hasPermission(permissions, Permission.CrewRecordsUploadCertificate)),
    requestUpdate: hasPermission(permissions, Permission.CrewRecordsRequestUpdate),
    export: hasPermission(permissions, Permission.CrewRecordsExport),
    viewRequests: hasPermission(permissions, Permission.MedicalRequestsView),
    createRequest: hasPermission(permissions, Permission.MedicalRequestsCreate),
  }
}
