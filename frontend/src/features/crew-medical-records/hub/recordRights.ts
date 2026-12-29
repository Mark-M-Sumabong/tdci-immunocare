import { hasPermission, Permission } from '../../../auth/permissions.ts'

/** What the hub offers. The API checks each again; clinical details follow its answers, not a permission read here. */
export type RecordRights = { edit: boolean; requestUpdate: boolean; export: boolean; viewRequests: boolean; createRequest: boolean }

export function recordRights(permissions: readonly string[]): RecordRights {
  return {
    edit: hasPermission(permissions, Permission.CrewRecordsEdit),
    requestUpdate: hasPermission(permissions, Permission.CrewRecordsRequestUpdate),
    export: hasPermission(permissions, Permission.CrewRecordsExport),
    viewRequests: hasPermission(permissions, Permission.MedicalRequestsView),
    createRequest: hasPermission(permissions, Permission.MedicalRequestsCreate),
  }
}
