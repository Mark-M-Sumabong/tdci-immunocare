import { HUB_MAX_SEARCH, HUB_MIN_SEARCH, HUB_RANGES, isValidRange } from '../../tracking/hub/hubQuery.ts'
import { addDays } from '../../../../components/calendar/calendarDates.ts'
import { APPROVALS_TABS, type ApprovalsListQuery, type ApprovalsTab } from '../types.ts'

// The queue's state, kept in its address: ?tab=&q=&department=&service=&clinic=&priority=&range=&from=&to=&sort=&page=. Pure.

/** The Urgent Requests tile's: Urgent and Critical together. */
export const URGENT_OR_CRITICAL = 'urgent-or-critical'
export const QUEUE_PRIORITIES = [URGENT_OR_CRITICAL, 'critical', 'urgent', 'standard'] as const

export type QueuePriority = (typeof QUEUE_PRIORITIES)[number]

/** `any`: no dates. A waiting request is never hidden just because it is old. */
export const QUEUE_RANGES = ['any', ...(Object.keys(HUB_RANGES) as (keyof typeof HUB_RANGES)[]), 'custom'] as const

export type QueueRange = (typeof QUEUE_RANGES)[number]

/** Each tab's orders, its own first. */
export const QUEUE_SORTS = {
  pending: ['priority', 'due', 'submitted'],
  approved: ['decided', 'priority', 'submitted'],
  rejected: ['decided', 'priority', 'submitted'],
  escalated: ['priority', 'submitted'],
  all: ['submitted', 'priority'],
} as const satisfies Record<ApprovalsTab, readonly string[]>

export const QUEUE_PAGE_SIZE = 10

export type QueueQuery = {
  tab: ApprovalsTab
  /** As typed, trimmed; shorter than 2 characters it isn't sent. */
  q: string
  department: number | null
  serviceType: number | null
  clinicId: number | null
  priority: QueuePriority | ''
  range: QueueRange
  /** Set with `custom` only. */
  from: string
  to: string
  sort: string
  page: number
}

export type QueueFilters = Pick<QueueQuery, 'q' | 'department' | 'serviceType' | 'clinicId' | 'priority' | 'range' | 'from' | 'to'>

export const NO_FILTERS: QueueFilters = { q: '', department: null, serviceType: null, clinicId: null, priority: '', range: 'any', from: '', to: '' }

const id = (value: string | null) => (value && /^[1-9]\d{0,8}$/.test(value) ? Number(value) : null)

/** The filters of an address; the clarifications' lists have the same ones. */
export function readFilters(params: URLSearchParams): QueueFilters {
  const from = params.get('from') ?? ''
  const to = params.get('to') ?? ''
  const range = QUEUE_RANGES.find((known) => known === params.get('range')) ?? 'any'
  const dated = range === 'custom' && isValidRange(from, to)
  return {
    q: (params.get('q') ?? '').trim().slice(0, HUB_MAX_SEARCH),
    department: id(params.get('department')),
    serviceType: id(params.get('service')),
    clinicId: id(params.get('clinic')),
    priority: QUEUE_PRIORITIES.find((known) => known === params.get('priority')) ?? '',
    range: range === 'custom' && !dated ? 'any' : range,
    from: dated ? from : '',
    to: dated ? to : '',
  }
}

/** The page of an address; the first when it isn't one. */
export function readPage(params: URLSearchParams): number {
  const page = Number(params.get('page'))
  return Number.isInteger(page) && page > 1 && page <= 1_000_000 ? page : 1
}

/** The state of an address. Anything unknown falls back, so an old link still opens a valid list. */
export function readQueueQuery(search: string): QueueQuery {
  const params = new URLSearchParams(search)
  const tab = APPROVALS_TABS.find((known) => known === params.get('tab')) ?? 'pending'
  const sorts: readonly string[] = QUEUE_SORTS[tab]
  return {
    ...readFilters(params),
    tab,
    sort: sorts.find((known) => known === params.get('sort')) ?? sorts[0],
    page: readPage(params),
  }
}

/** Adds the filters that are set to an address's query. */
export function writeFilters(params: URLSearchParams, query: QueueFilters): void {
  if (query.q.trim()) params.set('q', query.q.trim())
  if (query.department) params.set('department', String(query.department))
  if (query.serviceType) params.set('service', String(query.serviceType))
  if (query.clinicId) params.set('clinic', String(query.clinicId))
  if (query.priority) params.set('priority', query.priority)
  if (query.range !== 'any') params.set('range', query.range)
  if (query.range === 'custom') {
    params.set('from', query.from)
    params.set('to', query.to)
  }
}

/** The address's query, without what is at its default. No leading `?`. */
export function writeQueueQuery(query: QueueQuery): string {
  const params = new URLSearchParams()
  if (query.tab !== 'pending') params.set('tab', query.tab)
  writeFilters(params, query)
  if (query.sort !== QUEUE_SORTS[query.tab][0]) params.set('sort', query.sort)
  if (query.page > 1) params.set('page', String(query.page))
  return params.toString()
}

/** The days asked for; none with `any`. */
export function queueDates(query: Pick<QueueQuery, 'range' | 'from' | 'to'>, today: string): { from?: string; to?: string } {
  switch (query.range) {
    case 'any':
      return {}
    case 'custom':
      return { from: query.from, to: query.to }
    default:
      return { from: addDays(today, 1 - HUB_RANGES[query.range]), to: today }
  }
}

/** The filters as the API takes them. */
export function filterParams(query: QueueFilters, today: string): Omit<ApprovalsListQuery, 'tab' | 'sort' | 'page' | 'pageSize'> {
  return {
    q: query.q.length >= HUB_MIN_SEARCH ? query.q : undefined,
    department: query.department,
    serviceType: query.serviceType,
    clinicId: query.clinicId,
    priority: query.priority || undefined,
    ...queueDates(query, today),
  }
}

export function listQueryOf(query: QueueQuery, today: string): ApprovalsListQuery {
  return {
    tab: query.tab,
    ...filterParams(query, today),
    sort: query.sort,
    page: query.page,
    pageSize: QUEUE_PAGE_SIZE,
  }
}

/** Another tab keeps the filters, from its first page and in its own order. */
export function switchTab(query: QueueQuery, tab: ApprovalsTab): QueueQuery {
  return { ...query, tab, sort: QUEUE_SORTS[tab][0], page: 1 }
}

export function hasQueueFilters(query: QueueFilters): boolean {
  return Boolean(query.q || query.department || query.serviceType || query.clinicId || query.priority || query.range !== 'any')
}

export const QUEUE_TILES = ['pending', 'approvedToday', 'escalated', 'approvalTime', 'urgent'] as const

export type QueueTile = (typeof QUEUE_TILES)[number]

/** What a tile shows in the table. It counts the whole scope, so the other filters are dropped: both then agree. */
export function tileQuery(tile: QueueTile, today: string): QueueQuery {
  const open = (tab: ApprovalsTab, filters: Partial<QueueFilters> = {}): QueueQuery => ({ ...NO_FILTERS, ...filters, tab, sort: QUEUE_SORTS[tab][0], page: 1 })
  switch (tile) {
    case 'approvedToday':
      return open('approved', { range: 'custom', from: today, to: today })
    case 'escalated':
      return open('escalated')
    case 'approvalTime':
      return open('approved', { range: '7d' })
    case 'urgent':
      return open('pending', { priority: URGENT_OR_CRITICAL })
    default:
      return open('pending')
  }
}

/** Whether the table shows exactly what the tile counts (in any order, on any page). */
export function tileActive(tile: QueueTile, query: QueueQuery, today: string): boolean {
  const target = tileQuery(tile, today)
  return writeQueueQuery({ ...query, sort: target.sort, page: 1 }) === writeQueueQuery(target)
}
