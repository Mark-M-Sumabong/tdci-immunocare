import { hasPermission, Permission } from '../../../auth/permissions.ts'

/** What the hub offers. The API checks each again; clinical details follow its answers, not a permission read here. */
export type RecordRights = {
  /** Closes an update request. */
  edit: boolean
  /** Creates and updates records: they show clinical details, so it also needs the right to see those. */
  create: boolean
  requestUpdate: boolean
  export: boolean
  viewRequests: boolean
  createRequest: boolean
}

export function recordRights(permissions: readonly string[]): RecordRights {
  return {
    edit: hasPermission(permissions, Permission.CrewRecordsEdit),
    create: hasPermission(permissions, Permission.CrewRecordsEdit) && hasPermission(permissions, Permission.CrewRecordsViewClinical),
    requestUpdate: hasPermission(permissions, Permission.CrewRecordsRequestUpdate),
    export: hasPermission(permissions, Permission.CrewRecordsExport),
    viewRequests: hasPermission(permissions, Permission.MedicalRequestsView),
    createRequest: hasPermission(permissions, Permission.MedicalRequestsCreate),
  }
}
