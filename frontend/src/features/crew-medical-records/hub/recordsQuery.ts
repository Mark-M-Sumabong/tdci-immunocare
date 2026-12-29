import { addDays } from '../../../components/calendar/calendarDates.ts'
import { isDay } from '../../../components/data/filterQuery.ts'
import {
  COMPLIANCE_RESULTS,
  EXPIRY_CHOICES,
  MEDICAL_STATUSES,
  RECORD_PRESETS,
  type ComplianceResult,
  type ExpiryChoice,
  type MedicalStatus,
  type RecordFilters,
  type RecordPreset,
} from '../types.ts'

// The hub's state, kept in its address. Pure. Never a name: only the search text, ids and codes.

/** How many days each choice covers, today included. */
export const RECORD_RANGES = { '7d': 7, '30d': 30, '90d': 90, '365d': 365 } as const
export type RecordRange = keyof typeof RECORD_RANGES | 'custom'

export const DEFAULT_RANGE = '30d'
export const DEFAULT_SORT = 'name'
export const PAGE_SIZE = 10
export const MIN_SEARCH = 2
const MAX_SEARCH = 100
/** The API compares at most this many days. */
export const MAX_RANGE_DAYS = 366

export type RecordsQuery = {
  /** As typed, trimmed; shorter than 2 characters it isn't sent. */
  q: string
  status: MedicalStatus | ''
  vesselId: number | null
  /** A certificate type's code. */
  certificate: string
  expiry: ExpiryChoice | ''
  compliance: ComplianceResult | ''
  /** The tile that was clicked. */
  preset: RecordPreset | ''
  /** For the trends only; the table is as of today. */
  range: RecordRange
  /** Set with `custom` only. */
  from: string
  to: string
  sort: string
  page: number
  /** The crew member whose preview is open. */
  crewId: number | null
}

const SORT = /^-?(name|crewId|rank|vessel|status|nextExpiry|compliance)$/
const TYPE_CODE = /^[A-Z][A-Z0-9_]{0,39}$/

const known = <T extends string>(values: readonly T[], value: string | null): T | '' => values.find((v) => v === value) ?? ''
const readId = (value: string | null) => (value && /^[1-9]\d{0,8}$/.test(value) ? Number(value) : null)

/** Whether the trends can be asked for these days: real, in order, not in the future, at most 366. */
export function isValidRange(from: string, to: string, today: string): boolean {
  return isDay(from) && isDay(to) && from >= '1900-01-01' && from <= to && to <= today && addDays(from, MAX_RANGE_DAYS - 1) >= to
}

/** Anything unknown falls back, so an old or hand-edited link still opens a valid list. */
export function readRecordsQuery(search: string, today: string): RecordsQuery {
  const params = new URLSearchParams(search)
  const from = params.get('from') ?? ''
  const to = params.get('to') ?? ''
  const range = params.get('range') ?? DEFAULT_RANGE
  const custom = range === 'custom' && isValidRange(from, to, today)
  const certificate = params.get('certificate') ?? ''
  const sort = params.get('sort') ?? ''
  const page = Number(params.get('page'))
  return {
    q: (params.get('q') ?? '').trim().slice(0, MAX_SEARCH),
    status: known(MEDICAL_STATUSES, params.get('status')),
    vesselId: readId(params.get('vessel')),
    certificate: TYPE_CODE.test(certificate) ? certificate : '',
    expiry: known(EXPIRY_CHOICES, params.get('expiry')),
    compliance: known(COMPLIANCE_RESULTS, params.get('compliance')),
    preset: known(RECORD_PRESETS, params.get('preset')),
    range: custom ? 'custom' : Object.hasOwn(RECORD_RANGES, range) ? (range as RecordRange) : DEFAULT_RANGE,
    from: custom ? from : '',
    to: custom ? to : '',
    sort: SORT.test(sort) ? sort : DEFAULT_SORT,
    page: Number.isInteger(page) && page > 1 && page <= 1_000_000 ? page : 1,
    crewId: readId(params.get('crew')),
  }
}

/** The address's query, without what is at its default. No leading `?`. */
export function writeRecordsQuery(query: RecordsQuery): string {
  const params = new URLSearchParams()
  const set = (key: string, value: string | number | null) => {
    if (value) params.set(key, String(value))
  }
  set('q', query.q.trim())
  set('status', query.status)
  set('vessel', query.vesselId)
  set('certificate', query.certificate)
  set('expiry', query.expiry)
  set('compliance', query.compliance)
  set('preset', query.preset)
  if (query.range !== DEFAULT_RANGE) set('range', query.range)
  if (query.range === 'custom') {
    set('from', query.from)
    set('to', query.to)
  }
  if (query.sort !== DEFAULT_SORT) set('sort', query.sort)
  if (query.page > 1) set('page', query.page)
  set('crew', query.crewId)
  return params.toString()
}

/** The days to compare. Null for the last 30: the server then uses its own today, which can differ from this computer's. */
export function trendDates(query: Pick<RecordsQuery, 'range' | 'from' | 'to'>, today: string): { from: string; to: string } | null {
  if (query.range === 'custom') return { from: query.from, to: query.to }
  return query.range === DEFAULT_RANGE ? null : { from: addDays(today, 1 - RECORD_RANGES[query.range]), to: today }
}

export function filtersOf(query: RecordsQuery): RecordFilters {
  return {
    q: query.q.length >= MIN_SEARCH ? query.q : undefined,
    status: query.status || undefined,
    vessel: query.vesselId ?? undefined,
    certificateType: query.certificate || undefined,
    expiryWithin: query.expiry || undefined,
    compliance: query.compliance || undefined,
    preset: query.preset || undefined,
  }
}

const NO_FILTERS = { q: '', status: '', vesselId: null, certificate: '', expiry: '', compliance: '', preset: '', page: 1 } as const

/** Resets the table's filters; the trend's dates and the order stay. */
export function clearFilters(query: RecordsQuery): RecordsQuery {
  return { ...query, ...NO_FILTERS }
}

/** A tile counts all crew, so applying it drops the other filters: the table then shows the tile's own number. */
export function applyFigure(query: RecordsQuery, figure: Partial<Pick<RecordsQuery, 'preset' | 'compliance'>>): RecordsQuery {
  return { ...clearFilters(query), ...figure }
}

export function hasFilters(query: RecordsQuery): boolean {
  return Boolean(query.q || query.status || query.vesselId || query.certificate || query.expiry || query.compliance || query.preset)
}
