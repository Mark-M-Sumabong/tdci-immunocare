import { addDays } from '../../components/calendar/calendarDates.ts'
import { isValidPeriod } from '../workforce-readiness/workforceQuery.ts'
import { PEME_WAITS, type PemeCounts, type PemeFilters, type PemeWait } from './types.ts'

// The PEME tab's state, kept in its address. Pure. Never a crew member's name: only the search text, ids and codes.

/** Two tiles count several steps, so the filter has them as one choice each. */
export const PEME_GROUPS = {
  'any-approval': ['answer', 'approval'],
  'any-review': ['results', 'evaluation', 'release', 'under-review'],
} as const satisfies Record<string, readonly PemeWait[]>
export type PemeGroup = keyof typeof PEME_GROUPS
export type PemeStep = PemeWait | PemeGroup

/** How many days ahead each choice reaches, today included. */
export const APPOINTMENT_PERIODS = { '7d': 7, '30d': 30 } as const
export type AppointmentPeriod = keyof typeof APPOINTMENT_PERIODS | 'custom'

/** Those that won't finish in time first, then who waits longest. */
export const DEFAULT_PEME_SORT = 'attention'
const MIN_SEARCH = 2
const MAX_SEARCH = 100

export type PemeQuery = {
  /** As typed, trimmed; shorter than 2 characters it isn't sent. */
  q: string
  step: PemeStep | ''
  clinicId: number | null
  appointment: AppointmentPeriod | ''
  /** Set with `custom` only; both days included. */
  from: string
  to: string
  late: boolean
  /** Completed ones instead of the open ones. */
  completed: boolean
  sort: string
  page: number
}

const SORT = /^-?(attention|requestNumber|name|crewId|clinic|appointment|waiting|since|target|joining)$/

/** The steps this user can tell apart; the server refuses the others. */
export function visibleWaits(canSeeOutcome: boolean): PemeWait[] {
  return PEME_WAITS.filter((wait) => (canSeeOutcome ? wait !== 'under-review' : wait !== 'evaluation' && wait !== 'release'))
}

/** Anything unknown falls back, so an old or hand-edited link still opens a valid list. */
export function readPemeQuery(search: string, canSeeOutcome: boolean): PemeQuery {
  const params = new URLSearchParams(search)
  const from = params.get('from') ?? ''
  const to = params.get('to') ?? ''
  const appointment = params.get('appointment') ?? ''
  const custom = appointment === 'custom' && isValidPeriod(from, to)
  const steps: PemeStep[] = [...visibleWaits(canSeeOutcome), ...(Object.keys(PEME_GROUPS) as PemeGroup[])]
  const completed = params.get('completed') === 'true'
  const clinic = params.get('clinic') ?? ''
  const sort = params.get('sort') ?? ''
  const page = Number(params.get('page'))
  return {
    q: (params.get('q') ?? '').trim().slice(0, MAX_SEARCH),
    // A completed one waits for nothing.
    step: completed ? '' : (steps.find((step) => step === params.get('waiting')) ?? ''),
    clinicId: /^[1-9]\d{0,8}$/.test(clinic) ? Number(clinic) : null,
    appointment: custom ? 'custom' : Object.hasOwn(APPOINTMENT_PERIODS, appointment) ? (appointment as AppointmentPeriod) : '',
    from: custom ? from : '',
    to: custom ? to : '',
    late: !completed && params.get('late') === 'true',
    completed,
    sort: SORT.test(sort) ? sort : DEFAULT_PEME_SORT,
    page: Number.isInteger(page) && page > 1 && page <= 1_000_000 ? page : 1,
  }
}

/** The address's query, without what is at its default. No leading `?`. */
export function writePemeQuery(query: PemeQuery): string {
  const params = new URLSearchParams()
  const set = (key: string, value: string | number | boolean | null) => {
    if (value) params.set(key, String(value))
  }
  set('q', query.q.trim())
  set('waiting', query.step)
  set('clinic', query.clinicId)
  set('appointment', query.appointment)
  if (query.appointment === 'custom') {
    set('from', query.from)
    set('to', query.to)
  }
  set('late', query.late)
  set('completed', query.completed)
  if (query.sort !== DEFAULT_PEME_SORT) set('sort', query.sort)
  if (query.page > 1) set('page', query.page)
  return params.toString()
}

/** The appointment days asked for; null for any. */
export function appointmentDays(query: Pick<PemeQuery, 'appointment' | 'from' | 'to'>, today: string): { from: string; to: string } | null {
  if (query.appointment === '') return null
  return query.appointment === 'custom' ? { from: query.from, to: query.to } : { from: today, to: addDays(today, APPOINTMENT_PERIODS[query.appointment]) }
}

export function pemeFiltersOf(query: PemeQuery, today: string, canSeeOutcome: boolean): PemeFilters {
  const days = appointmentDays(query, today)
  const visible = visibleWaits(canSeeOutcome)
  const waits = query.step === '' ? [] : query.step in PEME_GROUPS ? PEME_GROUPS[query.step as PemeGroup] : [query.step as PemeWait]
  return {
    q: query.q.length >= MIN_SEARCH ? query.q : undefined,
    waiting: visible.filter((wait) => (waits as readonly PemeWait[]).includes(wait)).join(',') || undefined,
    clinic: query.clinicId ?? undefined,
    appointmentFrom: days?.from,
    appointmentTo: days?.to,
    late: query.late ? 'true' : undefined,
    completed: query.completed ? 'true' : undefined,
  }
}

const NO_FILTERS = { q: '', step: '', clinicId: null, appointment: '', from: '', to: '', late: false, completed: false, page: 1 } as const

/** Back to every open PEME; the order stays. */
export const clearPemeFilters = (query: PemeQuery): PemeQuery => ({ ...query, ...NO_FILTERS })

/** What a tile counts, of every open PEME: applying it drops the other filters, so the list shows its number. */
export type PemeTile = { step: PemeStep | ''; late: boolean }
/** Each tile by its count. The server counts it with the same filter. */
export const PEME_TILES = {
  open: { step: '', late: false },
  approval: { step: 'any-approval', late: false },
  confirmation: { step: 'confirmation', late: false },
  examination: { step: 'examination', late: false },
  review: { step: 'any-review', late: false },
  late: { step: '', late: true },
} as const satisfies Partial<Record<keyof PemeCounts, PemeTile>>
export const applyTile = (query: PemeQuery, tile: PemeTile): PemeQuery => ({ ...query, ...NO_FILTERS, ...tile })

/** Whether anything narrows the list, or it shows completed ones. */
export function isPemeNarrowed(query: PemeQuery): boolean {
  return Boolean(query.q || query.step || query.clinicId || query.appointment || query.late || query.completed)
}

export const isTileShown = (query: PemeQuery, tile: PemeTile): boolean => writePemeQuery({ ...query, page: 1 }) === writePemeQuery(applyTile(query, tile))

/** A completed PEME waits for nothing and can't be late, so the two kinds of filter take each other's place. */
export function applyPemeChoice(query: PemeQuery, patch: Partial<PemeQuery>): PemeQuery {
  if (patch.completed) return { ...query, ...patch, step: '', late: false, sort: DEFAULT_PEME_SORT }
  return { ...query, ...patch, ...(patch.step || patch.late ? { completed: false } : {}) }
}
