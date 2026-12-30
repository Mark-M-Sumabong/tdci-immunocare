import { hasPermission, Permission } from '../../auth/permissions.ts'

/** What the page offers. The API checks each again. */
export type WorkforceRights = {
  export: boolean
  createRequest: boolean
  viewRecord: boolean
}

export function workforceRights(permissions: readonly string[]): WorkforceRights {
  return {
    export: hasPermission(permissions, Permission.WorkforceExport),
    createRequest: hasPermission(permissions, Permission.MedicalRequestsCreate),
    viewRecord: hasPermission(permissions, Permission.CrewRecordsView),
  }
}
