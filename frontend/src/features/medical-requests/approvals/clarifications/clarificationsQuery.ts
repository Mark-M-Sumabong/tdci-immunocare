import { filterParams, QUEUE_PAGE_SIZE, readFilters, readPage, writeFilters, type QueueFilters } from '../queue/queueQuery.ts'
import { CLARIFICATION_TABS, type ApprovalsCounts, type ApprovalsTab, type ClarificationsCounts, type ClarificationsListQuery, type ClarificationTab } from '../types.ts'

// The clarifications page's state, kept in its address: ?tab= and the queue's filters and page. Pure.

export type ClarificationsQuery = QueueFilters & { tab: ClarificationTab; page: number }

export function readClarificationsQuery(search: string): ClarificationsQuery {
  const params = new URLSearchParams(search)
  return { ...readFilters(params), tab: CLARIFICATION_TABS.find((known) => known === params.get('tab')) ?? 'clarification', page: readPage(params) }
}

/** The address's query, without what is at its default. No leading `?`. */
export function writeClarificationsQuery(query: ClarificationsQuery): string {
  const params = new URLSearchParams()
  if (query.tab !== 'clarification') params.set('tab', query.tab)
  writeFilters(params, query)
  if (query.page > 1) params.set('page', String(query.page))
  return params.toString()
}

export function clarificationsListQuery(query: ClarificationsQuery, today: string): ClarificationsListQuery {
  return { tab: query.tab, ...filterParams(query, today), page: query.page, pageSize: QUEUE_PAGE_SIZE }
}

/** The page's tabs (decision 6), in order. The queue's own lists open in the queue, where they are decided. */
export const PAGE_TABS = ['pending', ...CLARIFICATION_TABS, 'approved', 'rejected'] as const

export type PageTab = (typeof PAGE_TABS)[number]

export const isClarificationTab = (tab: PageTab | 'all'): tab is ClarificationTab => CLARIFICATION_TABS.some((known) => known === tab)

/** Each list's count under the filters set now; undefined while it isn't known. */
export function pageCounts(own: ClarificationsCounts | null, queue: ApprovalsCounts | null): Record<PageTab | 'all', number | undefined> {
  return {
    all: queue?.all,
    pending: queue?.pending,
    clarification: own?.clarification,
    'pending-response': own?.pendingResponse,
    revised: own?.revised,
    approved: queue?.approved,
    rejected: queue?.rejected,
  }
}

/** Beyond any list's end: the queue then answers with its counts and nobody's name, so nobody is logged as shown. */
const NO_ROWS_PAGE = 1_000_000

export function queueCountsQuery(query: QueueFilters, today: string) {
  return { tab: 'all' as ApprovalsTab, ...filterParams(query, today), page: NO_ROWS_PAGE, pageSize: 1 }
}

/** The row's button, to return the focus to it when its details close. */
export const openClarificationId = (id: number) => `clarification-${id}`
