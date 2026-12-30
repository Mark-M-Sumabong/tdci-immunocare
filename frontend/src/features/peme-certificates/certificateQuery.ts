import { addDays } from '../../components/calendar/calendarDates.ts'
import { isValidPeriod } from '../workforce-readiness/workforceQuery.ts'
import {
  CERTIFICATE_PRESETS,
  CERTIFICATE_STATUSES,
  RENEWALS,
  type CertificateFilters,
  type CertificateMonth,
  type CertificatePreset,
  type CertificateStatus,
  type Renewal,
} from './types.ts'

// The page's state, kept in its address. Pure. Never a crew member's name: only the search text, ids and codes.

/** How many days ahead each choice reaches, today included. */
export const EXPIRY_PERIODS = { '30d': 30, '90d': 90, '365d': 365 } as const
export type ExpiryPeriod = keyof typeof EXPIRY_PERIODS | 'custom'

/** The page opens with what to renew, the soonest expiry first (section 5.1). */
export const DEFAULT_PRESET = 'to-renew'
export const DEFAULT_SORT = 'expiry'
export const PAGE_SIZE = 10
const MIN_SEARCH = 2
const MAX_SEARCH = 100
/** The API takes at most this many characters. */
const MAX_POSITION = 100

export type CertificateQuery = {
  /** As typed, trimmed; shorter than 2 characters it isn't sent. */
  q: string
  type: string
  status: CertificateStatus | ''
  renewal: Renewal | ''
  /** Required ones only: a month of the chart. */
  required: boolean
  expires: ExpiryPeriod | ''
  /** Set with `custom` only; both days included. */
  from: string
  to: string
  vesselId: number | null
  position: string
  /** The tile applied; `all` for none. */
  preset: CertificatePreset | 'all'
  sort: string
  page: number
  /** The crew member whose panel is open. */
  crewId: number | null
}

const SORT = /^-?(expiry|name|crewId|position|vessel|certificate|status|renewal|joining)$/

const known = <T extends string>(values: readonly T[], value: string | null): T | '' => values.find((v) => v === value) ?? ''
const readId = (value: string | null) => (value && /^[1-9]\d{0,8}$/.test(value) ? Number(value) : null)

/** Anything unknown falls back, so an old or hand-edited link still opens a valid list. */
export function readCertificateQuery(search: string): CertificateQuery {
  const params = new URLSearchParams(search)
  const from = params.get('from') ?? ''
  const to = params.get('to') ?? ''
  const expires = params.get('expires') ?? ''
  const custom = expires === 'custom' && isValidPeriod(from, to)
  const type = params.get('type') ?? ''
  const sort = params.get('sort') ?? ''
  const page = Number(params.get('page'))
  return {
    q: (params.get('q') ?? '').trim().slice(0, MAX_SEARCH),
    type: /^[A-Z_]{1,40}$/.test(type) ? type : '',
    status: known(CERTIFICATE_STATUSES, params.get('status')),
    renewal: known(RENEWALS, params.get('renewal')),
    required: params.get('required') === 'true',
    expires: custom ? 'custom' : Object.hasOwn(EXPIRY_PERIODS, expires) ? (expires as ExpiryPeriod) : '',
    from: custom ? from : '',
    to: custom ? to : '',
    vesselId: readId(params.get('vessel')),
    position: (params.get('position') ?? '').trim().slice(0, MAX_POSITION),
    preset: known([...CERTIFICATE_PRESETS, 'all'] as const, params.get('preset')) || DEFAULT_PRESET,
    sort: SORT.test(sort) ? sort : DEFAULT_SORT,
    page: Number.isInteger(page) && page > 1 && page <= 1_000_000 ? page : 1,
    crewId: readId(params.get('crew')),
  }
}

/** The address's query, without what is at its default. No leading `?`. */
export function writeCertificateQuery(query: CertificateQuery): string {
  const params = new URLSearchParams()
  const set = (key: string, value: string | number | boolean | null) => {
    if (value) params.set(key, String(value))
  }
  set('q', query.q.trim())
  set('type', query.type)
  set('status', query.status)
  set('renewal', query.renewal)
  set('required', query.required)
  set('expires', query.expires)
  if (query.expires === 'custom') {
    set('from', query.from)
    set('to', query.to)
  }
  set('vessel', query.vesselId)
  set('position', query.position)
  if (query.preset !== DEFAULT_PRESET) set('preset', query.preset)
  if (query.sort !== DEFAULT_SORT) set('sort', query.sort)
  if (query.page > 1) set('page', query.page)
  set('crew', query.crewId)
  return params.toString()
}

/** The expiry days asked for; null for any. `today` is the company's. */
export function expiryDays(query: Pick<CertificateQuery, 'expires' | 'from' | 'to'>, today: string): { from: string; to: string } | null {
  if (query.expires === '') return null
  return query.expires === 'custom' ? { from: query.from, to: query.to } : { from: today, to: addDays(today, EXPIRY_PERIODS[query.expires]) }
}

export function filtersOf(query: CertificateQuery, today: string): CertificateFilters {
  const days = expiryDays(query, today)
  return {
    q: query.q.length >= MIN_SEARCH ? query.q : undefined,
    type: query.type || undefined,
    status: query.status || undefined,
    renewal: query.renewal || undefined,
    required: query.required ? 'true' : undefined,
    expiresFrom: days?.from,
    expiresTo: days?.to,
    vessel: query.vesselId ?? undefined,
    position: query.position || undefined,
    preset: query.preset === 'all' ? undefined : query.preset,
  }
}

const NO_FILTERS = {
  q: '',
  type: '',
  status: '',
  renewal: '',
  required: false,
  expires: '',
  from: '',
  to: '',
  vesselId: null,
  position: '',
  page: 1,
} as const

/** Back to what to renew; the order stays. */
export function clearFilters(query: CertificateQuery): CertificateQuery {
  return { ...query, ...NO_FILTERS, preset: DEFAULT_PRESET }
}

/** A tile or month counts everyone's, so applying it drops the other filters: the list then shows its own number. */
export function applyPreset(query: CertificateQuery, preset: CertificateQuery['preset']): CertificateQuery {
  return { ...query, ...NO_FILTERS, preset }
}

export function applyMonth(query: CertificateQuery, month: Pick<CertificateMonth, 'from' | 'to'>): CertificateQuery {
  return { ...query, ...NO_FILTERS, preset: 'all', required: true, expires: 'custom', from: month.from, to: month.to }
}

export function isMonthShown(query: CertificateQuery, month: Pick<CertificateMonth, 'from' | 'to'>): boolean {
  return query.preset === 'all' && query.expires === 'custom' && query.from === month.from && query.to === month.to
}

/** Whether anything but the tile narrows the list. */
export function isNarrowed(query: CertificateQuery): boolean {
  return Boolean(query.q || query.type || query.status || query.renewal || query.required || query.expires || query.vesselId || query.position)
}

/** A status, renewal or expiry chosen by hand is a question of its own: a tile left on would mostly answer it with nothing. */
export function applyChoice(query: CertificateQuery, patch: Partial<CertificateQuery>): CertificateQuery {
  return { ...query, ...patch, ...(patch.status || patch.renewal || patch.expires ? { preset: 'all' as const } : {}) }
}
