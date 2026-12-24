import { REQUEST_ACTION_PAGES, type RequestActionPageId } from '../../../../routes/appRoute.ts'
import type { MedicalRequestStatus } from '../../types/medicalRequest.ts'
import type { RequestAction } from '../../types/requestDetail.ts'
import type { ChangeRequestKind } from './types.ts'

/** The kind of change request each action page makes (medical-request-actions.md, decision 3). */
export const ACTION_KINDS: Record<RequestActionPageId, ChangeRequestKind> = {
  edit: 'Edit',
  reschedule: 'Reschedule',
  escalate: 'Escalation',
  cancel: 'Cancellation',
}

export function isActionPage(action: RequestAction): action is RequestActionPageId {
  return (REQUEST_ACTION_PAGES as readonly string[]).includes(action)
}

/** The page that shows a waiting change request of this kind. A reopening shows with the cancellation it follows. */
export function pageOfKind(kind: ChangeRequestKind): RequestActionPageId {
  return REQUEST_ACTION_PAGES.find((page) => ACTION_KINDS[page] === kind) ?? 'cancel'
}

/**
 * The page the action's button opens, or null for one with a dialog on the request page. Cancel has both: before the
 * approval it cancels at once in its dialog, after that it is asked for on its page (decision 13).
 */
export function pageOf(action: RequestAction, status: MedicalRequestStatus): RequestActionPageId | null {
  return isActionPage(action) && !(action === 'cancel' && status === 'PendingApproval') ? action : null
}
