import { addDays } from '../../components/calendar/calendarDates.ts'
import { isDay } from '../../components/data/filterQuery.ts'
import {
  BLOCKERS,
  JOINING_READINESS,
  PROGRESS,
  READINESS,
  WORKFORCE_PRESETS,
  type BlockerCode,
  type JoiningReadiness,
  type Progress,
  type Readiness,
  type WorkforceFilters,
  type WorkforcePreset,
  type WorkforceVessel,
  type WorkforceWeek,
} from './types.ts'

// The page's state, kept in its address. Pure. Never a crew member's name: only the search text, ids and codes.

/** How many days ahead each choice reaches, today included. */
export const JOINING_PERIODS = { '7d': 7, '30d': 30, '90d': 90 } as const
export type JoiningPeriod = keyof typeof JOINING_PERIODS | 'custom'

/** Who needs attention first, then the soonest joining (section 3.5). */
export const DEFAULT_SORT = 'attention'
export const PAGE_SIZE = 10
const MIN_SEARCH = 2
const MAX_SEARCH = 100
/** The API takes at most this many characters. */
const MAX_POSITION = 100

export type WorkforceQuery = {
  /** As typed, trimmed; shorter than 2 characters it isn't sent. */
  q: string
  /** On board of it, or joining it next. */
  vesselId: number | null
  /** Joining it next: a row of the By vessel table. */
  joiningVesselId: number | null
  position: string
  readiness: Readiness | ''
  onJoining: JoiningReadiness | ''
  blocker: BlockerCode | ''
  progress: Progress | ''
  joining: JoiningPeriod | ''
  /** Set with `custom` only; both days included. */
  from: string
  to: string
  /** The tile that was clicked. */
  preset: WorkforcePreset | ''
  sort: string
  page: number
  /** The crew member whose panel is open. */
  crewId: number | null
}

const SORT = /^(attention|-?(joining|name|crewId|position|vessel|readiness|onJoining|blocker))$/

const known = <T extends string>(values: readonly T[], value: string | null): T | '' => values.find((v) => v === value) ?? ''
const readId = (value: string | null) => (value && /^[1-9]\d{0,8}$/.test(value) ? Number(value) : null)

/** Whether the list can be asked for these days: real, in order, and in a year the API takes. */
export function isValidPeriod(from: string, to: string): boolean {
  return isDay(from) && isDay(to) && from >= '1900-01-01' && to < '9000-01-01' && from <= to
}

/** Anything unknown falls back, so an old or hand-edited link still opens a valid list. */
export function readWorkforceQuery(search: string): WorkforceQuery {
  const params = new URLSearchParams(search)
  const from = params.get('from') ?? ''
  const to = params.get('to') ?? ''
  const joining = params.get('joining') ?? ''
  const custom = joining === 'custom' && isValidPeriod(from, to)
  const sort = params.get('sort') ?? ''
  const page = Number(params.get('page'))
  return {
    q: (params.get('q') ?? '').trim().slice(0, MAX_SEARCH),
    vesselId: readId(params.get('vessel')),
    joiningVesselId: readId(params.get('joiningVessel')),
    position: (params.get('position') ?? '').trim().slice(0, MAX_POSITION),
    readiness: known(READINESS, params.get('readiness')),
    onJoining: known(JOINING_READINESS, params.get('onJoining')),
    blocker: known(BLOCKERS, params.get('blocker')),
    progress: known(PROGRESS, params.get('progress')),
    joining: custom ? 'custom' : Object.hasOwn(JOINING_PERIODS, joining) ? (joining as JoiningPeriod) : '',
    from: custom ? from : '',
    to: custom ? to : '',
    preset: known(WORKFORCE_PRESETS, params.get('preset')),
    sort: SORT.test(sort) ? sort : DEFAULT_SORT,
    page: Number.isInteger(page) && page > 1 && page <= 1_000_000 ? page : 1,
    crewId: readId(params.get('crew')),
  }
}

/** The address's query, without what is at its default. No leading `?`. */
export function writeWorkforceQuery(query: WorkforceQuery): string {
  const params = new URLSearchParams()
  const set = (key: string, value: string | number | null) => {
    if (value) params.set(key, String(value))
  }
  set('q', query.q.trim())
  set('vessel', query.vesselId)
  set('joiningVessel', query.joiningVesselId)
  set('position', query.position)
  set('readiness', query.readiness)
  set('onJoining', query.onJoining)
  set('blocker', query.blocker)
  set('progress', query.progress)
  set('joining', query.joining)
  if (query.joining === 'custom') {
    set('from', query.from)
    set('to', query.to)
  }
  set('preset', query.preset)
  if (query.sort !== DEFAULT_SORT) set('sort', query.sort)
  if (query.page > 1) set('page', query.page)
  set('crew', query.crewId)
  return params.toString()
}

/** The joining days asked for; null for any. `today` is the company's. */
export function joiningDays(query: Pick<WorkforceQuery, 'joining' | 'from' | 'to'>, today: string): { from: string; to: string } | null {
  if (query.joining === '') return null
  return query.joining === 'custom' ? { from: query.from, to: query.to } : { from: today, to: addDays(today, JOINING_PERIODS[query.joining]) }
}

export function filtersOf(query: WorkforceQuery, today: string): WorkforceFilters {
  const days = joiningDays(query, today)
  return {
    q: query.q.length >= MIN_SEARCH ? query.q : undefined,
    vessel: query.vesselId ?? undefined,
    joiningVessel: query.joiningVesselId ?? undefined,
    position: query.position || undefined,
    readiness: query.readiness || undefined,
    onJoining: query.onJoining || undefined,
    blocker: query.blocker || undefined,
    progress: query.progress || undefined,
    joiningFrom: days?.from,
    joiningTo: days?.to,
    preset: query.preset || undefined,
  }
}

const NO_FILTERS = {
  q: '',
  vesselId: null,
  joiningVesselId: null,
  position: '',
  readiness: '',
  onJoining: '',
  blocker: '',
  progress: '',
  joining: '',
  from: '',
  to: '',
  preset: '',
  page: 1,
} as const

/** Resets the list's filters; its order stays. */
export function clearFilters(query: WorkforceQuery): WorkforceQuery {
  return { ...query, ...NO_FILTERS }
}

/** A tile, week or vessel counts all crew, so applying it drops the other filters: the list then shows its own number. */
export function applyFigure(query: WorkforceQuery, figure: Partial<Omit<WorkforceQuery, 'sort' | 'page' | 'crewId'>>): WorkforceQuery {
  return { ...clearFilters(query), ...figure }
}

export function hasFilters(query: WorkforceQuery): boolean {
  return Boolean(
    query.q ||
      query.vesselId ||
      query.joiningVesselId ||
      query.position ||
      query.readiness ||
      query.onJoining ||
      query.blocker ||
      query.progress ||
      query.joining ||
      query.preset,
  )
}

export function weekFigure(week: Pick<WorkforceWeek, 'from' | 'to'>) {
  return { joining: 'custom', from: week.from, to: week.to } as const
}

export function isWeekShown(query: WorkforceQuery, week: Pick<WorkforceWeek, 'from' | 'to'>): boolean {
  return query.joining === 'custom' && query.from === week.from && query.to === week.to
}

/** A vessel's counts are for the next 30 days. One without a joining that soon shows whoever joins it later. */
export function vesselFigure(vessel: WorkforceVessel): Pick<WorkforceQuery, 'joiningVesselId' | 'preset'> {
  return { joiningVesselId: vessel.vessel.id, preset: vessel.joiningSoon > 0 ? 'joining-soon' : '' }
}
