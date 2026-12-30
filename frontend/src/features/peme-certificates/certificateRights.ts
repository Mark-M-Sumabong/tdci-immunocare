import { hasPermission, Permission } from '../../auth/permissions.ts'
import type { PemeTab } from '../../routes/appRoute.ts'
import { recordRights } from '../crew-medical-records/hub/recordRights.ts'

/** What the page offers. The API checks each again. */
export type CertificateRights = {
  export: boolean
  createRequest: boolean
  /** Also shows certificates that aren't required. */
  viewRecord: boolean
  upload: boolean
  /** The server's rule for outcomes: clearance or clinical access. */
  canSeeOutcome: boolean
}

export function certificateRights(permissions: readonly string[]): CertificateRights {
  const viewRecord = hasPermission(permissions, Permission.CrewRecordsView)
  return {
    export: hasPermission(permissions, Permission.PemeExport),
    createRequest: hasPermission(permissions, Permission.MedicalRequestsCreate),
    viewRecord,
    // The records wizard is a page of the crew medical records.
    upload: viewRecord && recordRights(permissions).create,
    canSeeOutcome: hasPermission(permissions, Permission.MedicalRequestsViewClearance) || hasPermission(permissions, Permission.MedicalRequestsViewClinicalDocuments),
  }
}

/** The tabs of someone who may open the page, in order. */
export function pemeTabs(permissions: readonly string[]): PemeTab[] {
  return [
    'certificates',
    ...(hasPermission(permissions, Permission.MedicalRequestsView) ? (['requests'] as const) : []),
    ...(hasPermission(permissions, Permission.PemeManage) ? (['rules'] as const) : []),
  ]
}
