import { hasPermission, Permission } from '../../auth/permissions.ts'
import { recordRights } from '../crew-medical-records/hub/recordRights.ts'

/** What the page offers. The API checks each again. */
export type CertificateRights = {
  export: boolean
  createRequest: boolean
  /** Also shows certificates that aren't required. */
  viewRecord: boolean
  upload: boolean
}

export function certificateRights(permissions: readonly string[]): CertificateRights {
  const viewRecord = hasPermission(permissions, Permission.CrewRecordsView)
  return {
    export: hasPermission(permissions, Permission.PemeExport),
    createRequest: hasPermission(permissions, Permission.MedicalRequestsCreate),
    viewRecord,
    // The records wizard is a page of the crew medical records.
    upload: viewRecord && recordRights(permissions).create,
  }
}
