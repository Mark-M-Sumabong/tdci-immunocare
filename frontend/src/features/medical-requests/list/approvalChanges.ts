import type { ApiSchemas } from '../../../api/apiTypes.ts'
import { appPaths } from '../../../routes/appRoute.ts'
import { pageOfKind } from '../detail/actions/actionPages.ts'
import { requestJson } from '../services/http.ts'

/** An approval step or an escalation waiting for the user, and one of their past decisions (GET /api/approvals/mine). */
export type WaitingChange = ApiSchemas['ApprovalQueueItem']
export type DecidedChange = ApiSchemas['ApprovalDecidedItem']
export type ApprovalChanges = ApiSchemas['ApprovalQueuePage']

export const CHANGES_SHOWN = ['pending', 'decided'] as const

export type ChangesShown = (typeof CHANGES_SHOWN)[number]

/** How many decisions the API sends at most. */
export const DECIDED_LIMIT = 50

/** Every item at once, already in order: the list has no pages. */
export type ApprovalChangesService = (shown: ChangesShown, signal?: AbortSignal) => Promise<ApprovalChanges>

export const apiApprovalChanges: ApprovalChangesService = (status, signal) =>
  requestJson<ApprovalChanges>('/mine', { base: '/api/approvals', query: { status }, signal })

/** What the address says (`?show=decided`); anything else shows what is waiting. */
export function readShown(search: string): ChangesShown {
  return new URLSearchParams(search).get('show') === 'decided' ? 'decided' : 'pending'
}

/** Where a waiting change is decided: its own page, which leads back here. */
export function waitingPath(item: Pick<WaitingChange, 'requestId' | 'kind'>): string {
  return appPaths.requestAction(item.requestId, pageOfKind(item.kind), 'changes')
}

/**
 * Where a decision leads. A cancellation and a reopening stay readable on their page; an edit's or a reschedule's page
 * is its form again once it is finished, so those lead to the request.
 */
export function decidedPath(item: Pick<DecidedChange, 'requestId' | 'kind'>): string {
  return item.kind === 'Cancellation' || item.kind === 'Reopen' ? waitingPath(item) : appPaths.request(item.requestId, 'changes')
}
