import { Permission, hasPermission } from '../../../../../auth/permissions.ts'

/** What the viewer may do on the tab. The server checks each command again. */
export type CommunicationPermissions = {
  canPost: boolean
  canRecord: boolean
  canManageNotes: boolean
  canSendExternal: boolean
  canViewClinical: boolean
}

/**
 * From the permissions held and the viewer's access to this request: someone who can only read it reads its messages
 * and writes nothing, whatever permissions they hold (medical-request-tracking.md, T-3).
 */
export function communicationPermissions(held: readonly string[], readOnly: boolean): CommunicationPermissions {
  const writes = !readOnly
  return {
    canPost: writes && hasPermission(held, Permission.MedicalRequestsPostMessage),
    canRecord: writes && hasPermission(held, Permission.MedicalRequestsRecordExternalMessage),
    canManageNotes: writes && hasPermission(held, Permission.MedicalRequestsManageNoteItems),
    canSendExternal: writes && hasPermission(held, Permission.MedicalRequestsSendExternalUpdate),
    canViewClinical: hasPermission(held, Permission.MedicalRequestsViewClinicalDocuments),
  }
}
