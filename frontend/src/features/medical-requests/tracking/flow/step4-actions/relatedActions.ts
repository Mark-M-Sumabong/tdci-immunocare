import { appPaths } from '../../../../../routes/appRoute.ts'
import { formatMoment } from '../../../create/format.ts'
import { at } from '../../../detail/actions/actionText.ts'
import { doneText, type Done } from '../../../detail/doneText.ts'
import type { RequestAction } from '../../../types/requestDetail.ts'
import type { RelatedAction } from '../../types.ts'
import { ft } from '../flowText.ts'

/** What an action just did, for the banner: the request page's own, or step 4's. */
export type ActionDone =
  | Done
  | { kind: 'submitted' | 'draft' | 'noteAdded' | 'unassigned' | 'linked' | 'unlinked' }
  | { kind: 'assigned'; name: string; looksClinical: boolean }
  | { kind: 'reminded'; nextAt: string | null; looksClinical: boolean }

export function actionDoneText(done: ActionDone): { title: string; message?: string } {
  switch (done.kind) {
    case 'submitted':
    case 'draft':
      return { title: at(`done.${done.kind}`) }
    case 'noteAdded':
    case 'unassigned':
    case 'linked':
    case 'unlinked':
      return { title: ft(`actions.done.${done.kind}`) }
    case 'assigned':
      return { title: ft('actions.done.assigned', { name: done.name }), message: ft('actions.done.assignedText') }
    case 'reminded':
      return {
        title: ft('actions.done.reminded'),
        message: [ft('actions.done.remindedText'), done.nextAt ? ft('actions.reminder.next', { time: formatMoment(done.nextAt) }) : null].filter(Boolean).join(' '),
      }
    default:
      return { title: doneText(done, 'title'), message: doneText(done, 'message') }
  }
}

/**
 * The page of an action that has one instead of a form here (decision 7); null for the others. Reopening is on the
 * cancellation's page.
 */
export function actionPagePath(id: number, action: Pick<RelatedAction, 'code' | 'opens'>): string | null {
  if (action.opens !== 'page') {
    return null
  }
  return appPaths.requestAction(id, action.code === 'reopen' ? 'cancel' : action.code === 'escalate' ? 'escalate' : 'edit', 'team')
}

/** The actions whose forms need what the request page's Overview holds: the appointment, the procedures or the documents. */
const NEEDS_OVERVIEW: readonly RequestAction[] = ['confirm-schedule', 'check-in', 'update-progress', 'record-results', 'correct-results', 'finalize']

export function needsOverview(code: string): boolean {
  return (NEEDS_OVERVIEW as readonly string[]).includes(code)
}

/** The list's groups, in order, without the empty ones. "Update Request Status" holds the next-step commands: there is no free status choice. */
export function groupActions(actions: readonly RelatedAction[]) {
  return (['status', 'request'] as const).map((key) => ({ key, actions: actions.filter((action) => action.group === key) })).filter((group) => group.actions.length > 0)
}
