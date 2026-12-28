import { addDays } from '../../../../components/calendar/calendarDates.ts'
import { isDay } from '../../../../components/data/filterQuery.ts'
import type { TrackingFilters, TrackingScope } from '../types.ts'

// The hub's state, kept in its address: ?tab=&q=&service=&clinic=&crew=&status=&range=&from=&to=&sort=&page=. Pure.

/** The tabs that show requests. "Track Request" is a page of its own (/medical-requests/track). */
export const HUB_TABS = ['my', 'team', 'all', 'crew', 'clinic', 'export'] as const

export type HubTab = (typeof HUB_TABS)[number]

/** The Status filter's groups, as the tiles count them (decision 4), then the statuses. */
export const HUB_STATUS_GROUPS = ['in-progress', 'with-issues', 'closed'] as const
export const HUB_STATUSES = ['PendingApproval', 'Approved', 'Scheduled', 'InProgress', 'ForReview', 'Completed', 'Rejected', 'Cancelled'] as const

export type HubStatus = (typeof HUB_STATUS_GROUPS)[number] | (typeof HUB_STATUSES)[number]

/** How many days each choice covers, today included. */
export const HUB_RANGES = { '7d': 7, '30d': 30, '90d': 90, '365d': 365 } as const

export type HubRange = keyof typeof HUB_RANGES | 'custom'

export const DEFAULT_RANGE = '30d'
export const DEFAULT_SORT = '-requested'
export const HUB_PAGE_SIZE = 10
export const HUB_MIN_SEARCH = 2
export const HUB_MAX_SEARCH = 100
/** The tiles count at most two years (DashboardRange.MaxDays). */
export const MAX_RANGE_DAYS = 731

export type HubQuery = {
  tab: HubTab
  /** As typed, trimmed; shorter than 2 characters it isn't sent. */
  q: string
  serviceType: number | null
  clinicId: number | null
  /** Only on By Crew: the crew member whose requests are open. */
  crewId: number | null
  status: HubStatus | ''
  range: HubRange
  /** Set with `custom` only. */
  from: string
  to: string
  sort: string
  page: number
}

const SORT = /^-?(requested|appointment|crew|status|target)$/

function readId(value: string | null): number | null {
  return value && /^[1-9]\d{0,8}$/.test(value) ? Number(value) : null
}

/** Whether both days can be asked for: real, in order, not longer than two years, and in a year the API takes. */
export function isValidRange(from: string, to: string): boolean {
  return isDay(from) && isDay(to) && from >= '1900-01-01' && to < '9000-01-01' && from <= to && addDays(from, MAX_RANGE_DAYS - 1) >= to
}

/** The tabs a user gets: Team and All need their permission. */
export function visibleTabs(can: { viewTeam: boolean; viewAll: boolean; export: boolean }): HubTab[] {
  return HUB_TABS.filter((tab) => (tab === 'team' ? can.viewTeam : tab === 'all' ? can.viewAll : tab === 'export' ? can.export : true))
}

/**
 * What the menu's "Team Requests" opens: the team's when the user may see them, otherwise their own. Someone in no team
 * who may see everything gets that instead of a team tab that is always empty.
 */
export function defaultTab(tabs: readonly HubTab[], inTeam: boolean): HubTab {
  if (!inTeam && tabs.includes('all')) return 'all'
  return tabs.includes('team') ? 'team' : 'my'
}

/** The state of an address. Anything unknown, or a tab the user doesn't have, falls back, so an old link still opens a valid list. */
export function readHubQuery(search: string, tabs: readonly HubTab[], inTeam: boolean): HubQuery {
  const params = new URLSearchParams(search)
  const tab = tabs.find((known) => known === params.get('tab')) ?? defaultTab(tabs, inTeam)
  const status = [...HUB_STATUS_GROUPS, ...HUB_STATUSES].find((known) => known === params.get('status')) ?? ''
  const from = params.get('from') ?? ''
  const to = params.get('to') ?? ''
  const range = params.get('range') ?? DEFAULT_RANGE
  const custom = range === 'custom' && isValidRange(from, to)
  const sort = params.get('sort') ?? ''
  const page = Number(params.get('page'))
  return {
    tab,
    q: (params.get('q') ?? '').trim().slice(0, HUB_MAX_SEARCH),
    serviceType: readId(params.get('service')),
    clinicId: readId(params.get('clinic')),
    crewId: tab === 'crew' ? readId(params.get('crew')) : null,
    status,
    range: custom ? 'custom' : Object.hasOwn(HUB_RANGES, range) ? (range as HubRange) : DEFAULT_RANGE,
    from: custom ? from : '',
    to: custom ? to : '',
    sort: SORT.test(sort) ? sort : DEFAULT_SORT,
    page: Number.isInteger(page) && page > 1 && page <= 1_000_000 ? page : 1,
  }
}

/** The address's query, without what is at its default. No leading `?`. */
export function writeHubQuery(query: HubQuery, tabs: readonly HubTab[], inTeam: boolean): string {
  const params = new URLSearchParams()
  if (query.tab !== defaultTab(tabs, inTeam)) params.set('tab', query.tab)
  if (query.q.trim()) params.set('q', query.q.trim())
  if (query.serviceType) params.set('service', String(query.serviceType))
  if (query.clinicId) params.set('clinic', String(query.clinicId))
  if (query.crewId) params.set('crew', String(query.crewId))
  if (query.status) params.set('status', query.status)
  if (query.range !== DEFAULT_RANGE) params.set('range', query.range)
  if (query.range === 'custom') {
    params.set('from', query.from)
    params.set('to', query.to)
  }
  if (query.sort !== DEFAULT_SORT) params.set('sort', query.sort)
  if (query.page > 1) params.set('page', String(query.page))
  return params.toString()
}

/** By Crew, By Clinic and Reports & Export cover everything the user can open (section 2, decision 1). */
export function scopeOf(tab: HubTab): TrackingScope {
  return tab === 'my' || tab === 'team' || tab === 'all' ? tab : 'accessible'
}

/** What the tab groups by; null once a group is open, or on the other tabs. */
export function groupOf(query: Pick<HubQuery, 'tab' | 'crewId' | 'clinicId'>): 'crew' | 'clinic' | null {
  if (query.tab === 'crew') return query.crewId ? null : 'crew'
  if (query.tab === 'clinic') return query.clinicId ? null : 'clinic'
  return null
}

/** The days asked for, always both: the tiles and the table then count the same requests. */
export function datesOf(query: Pick<HubQuery, 'range' | 'from' | 'to'>, today: string): { from: string; to: string } {
  return query.range === 'custom' ? { from: query.from, to: query.to } : { from: addDays(today, 1 - HUB_RANGES[query.range]), to: today }
}

export function filtersOf(query: HubQuery, today: string): TrackingFilters {
  return {
    scope: scopeOf(query.tab),
    q: query.q.length >= HUB_MIN_SEARCH ? query.q : undefined,
    serviceType: query.serviceType,
    clinicId: query.clinicId,
    crewId: query.crewId,
    status: query.status || undefined,
    ...datesOf(query, today),
  }
}

/** Another tab keeps the filters, from its first page; a group opened on By Crew or By Clinic closes. */
export function switchTab(query: HubQuery, tab: HubTab): HubQuery {
  return { ...query, tab, crewId: null, clinicId: tab === 'clinic' || query.tab === 'clinic' ? null : query.clinicId, page: 1 }
}

/** A tile counts the whole scope, so applying it drops the other filters: the table then shows the tile's own number. */
export function applyTile(query: HubQuery, status: HubStatus | ''): HubQuery {
  return { ...query, status, q: '', serviceType: null, clinicId: null, crewId: null, page: 1 }
}

/** Reset: the tab, and its order, as they first open. */
export function resetFilters(query: HubQuery): HubQuery {
  return { ...applyTile(query, ''), range: DEFAULT_RANGE, from: '', to: '', sort: DEFAULT_SORT }
}

export function hasHubFilters(query: HubQuery): boolean {
  return Boolean(query.q || query.serviceType || query.clinicId || query.crewId || query.status || query.range !== DEFAULT_RANGE)
}

/** "Aquino, Ana" → "AA": the initials beside a name written family name first, given name's first, as elsewhere. */
export function crewInitials(name: string): string {
  const [family = '', given = ''] = name.split(',').map((part) => part.trim())
  return `${given.charAt(0)}${family.charAt(0)}`.toUpperCase()
}

/** Today on this computer's calendar, `YYYY-MM-DD`. */
export function localToday(now: Date = new Date()): string {
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`
}
