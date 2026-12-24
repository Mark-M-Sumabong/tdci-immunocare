import { REQUEST_ACTION_PAGES, type RequestActionPageId } from '../../../../routes/appRoute.ts'
import type { RequestAction } from '../../types/requestDetail.ts'
import type { ChangeRequestKind } from './types.ts'

/** The kind of change request each action page makes (medical-request-actions.md, decision 3). */
export const ACTION_KINDS: Record<RequestActionPageId, ChangeRequestKind> = {
  edit: 'Edit',
  reschedule: 'Reschedule',
  escalate: 'Escalation',
  cancel: 'Cancellation',
}

/**
 * What a header button opens. Each action moves from its dialog to its page when its part ships (X-9): Edit in Part B,
 * Reschedule in Part C, Cancel in Part E. Escalate never had a dialog, and the API doesn't offer it before Part D.
 */
const OPENS: Record<RequestActionPageId, 'dialog' | 'page'> = {
  edit: 'dialog',
  reschedule: 'dialog',
  escalate: 'page',
  cancel: 'dialog',
}

export function isActionPage(action: RequestAction): action is RequestActionPageId {
  return (REQUEST_ACTION_PAGES as readonly string[]).includes(action)
}

/** The page the action's button opens, or null while it opens its dialog on the request page. */
export function pageOf(action: RequestAction): RequestActionPageId | null {
  return isActionPage(action) && OPENS[action] === 'page' ? action : null
}
