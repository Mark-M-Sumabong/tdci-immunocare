import { appPaths, type RequestOrigin } from './appRoute.ts'

/** The request lists a detail page leads back to, and Track Another Request's search. */
export type RequestList = 'my-requests' | RequestOrigin | 'track'

const BASE: Record<RequestList, string> = {
  'my-requests': appPaths.myRequests,
  approvals: appPaths.approvals,
  changes: appPaths.approvalChanges,
  clarifications: appPaths.clarifications,
  team: appPaths.teamRequests,
  track: appPaths.track,
}

/**
 * The last address of each list in this page load, with its tab, search, sort and page (medical-request-approvals.md,
 * A6). Kept in memory only, never in storage: after a reload Back to List opens the list's first page.
 */
const lastAddress = new Map<RequestList, string>()

/** Called by a list each time it writes its state into its address. */
export function rememberListAddress(list: RequestList, query: string): void {
  lastAddress.set(list, `${BASE[list]}${query ? `?${query}` : ''}`)
}

/** Where Back to List and the breadcrumb lead: the list as it was left, or its first page. */
export function listAddress(list: RequestList): string {
  return lastAddress.get(list) ?? BASE[list]
}
