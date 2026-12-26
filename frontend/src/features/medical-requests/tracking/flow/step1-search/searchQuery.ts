import { isDay } from '../../../../../components/data/filterQuery.ts'
import { HUB_MAX_SEARCH, HUB_MIN_SEARCH, HUB_STATUS_GROUPS, HUB_STATUSES, type HubStatus } from '../../hub/hubQuery.ts'
import { SEARCH_BY, type SearchBy, type TrackingItem, type TrackingMatch, type TrackingSearchQuery, type TrackingSearchResult } from '../../types.ts'

// Step 1's state, kept in its address: ?by=&value=&crew=&service=&clinic=&status=&from=&to=&mine=&page=, or ?preset=&page=. Pure.

/** The Quick Track presets, in the card's order. The server leaves out those the user may not see. */
export const QUICK_TRACK_PRESETS = ['my-recent', 'in-progress', 'pending-results', 'for-clearance', 'ready-for-deployment'] as const

export type QuickTrackPreset = (typeof QUICK_TRACK_PRESETS)[number]

/** A crew member chosen in the filter; one read from an address has no name until a request of theirs is found. */
export type CrewChoice = { id: number; name: string; code: string }

export type SearchForm = {
  by: SearchBy
  value: string
  crew: CrewChoice | null
  serviceType: number | null
  clinicId: number | null
  status: HubStatus | ''
  from: string
  to: string
  mine: boolean
}

/** What the result card shows: nothing yet, a search, or a preset's list. */
export type Asked = { kind: 'search'; form: SearchForm; page: number } | { kind: 'preset'; preset: QuickTrackPreset; page: number } | null

export const EMPTY_SEARCH: SearchForm = {
  by: 'requestId',
  value: '',
  crew: null,
  serviceType: null,
  clinicId: null,
  status: '',
  from: '',
  to: '',
  mine: false,
}

export type SearchProblem = { field: 'value'; key: 'tooShort' | 'nothing' } | { field: 'dates'; key: 'dates' }

/** Real days in years the API takes, in order; either may be left out. */
function areDates(from: string, to: string): boolean {
  const day = (text: string) => text === '' || (isDay(text) && text >= '1900-01-01' && text < '9000-01-01')
  return day(from) && day(to) && (from === '' || to === '' || from <= to)
}

const hasFilter = (form: SearchForm) =>
  Boolean(form.crew || form.serviceType || form.clinicId || form.status || form.from || form.to || form.mine)

/** Why the form can't be searched yet; null when it can. The server checks the same again. */
export function searchProblem(form: SearchForm): SearchProblem | null {
  const value = form.value.trim()
  if (value.length > 0 && value.length < HUB_MIN_SEARCH) {
    return { field: 'value', key: 'tooShort' }
  }
  if (!areDates(form.from, form.to)) {
    return { field: 'dates', key: 'dates' }
  }
  return value === '' && !hasFilter(form) ? { field: 'value', key: 'nothing' } : null
}

/** The form as the API's parameters. Search By is only sent with something to search for. */
export function searchParameters(form: SearchForm, page: number): TrackingSearchQuery {
  const value = form.value.trim()
  return {
    ...(value ? { by: form.by, value } : {}),
    mine: form.mine,
    crewId: form.crew?.id,
    serviceType: form.serviceType,
    clinicId: form.clinicId,
    status: form.status || undefined,
    from: form.from || undefined,
    to: form.to || undefined,
    page,
  }
}

function readId(value: string | null): number | null {
  return value && /^[1-9]\d{0,8}$/.test(value) ? Number(value) : null
}

/** The state of an address. Unknown or impossible parts are dropped; an address that asks nothing shows an empty form. */
export function readSearch(search: string): { form: SearchForm; asked: Asked } {
  const params = new URLSearchParams(search)
  const number = Number(params.get('page'))
  const page = Number.isInteger(number) && number > 1 && number <= 1_000_000 ? number : 1
  const preset = QUICK_TRACK_PRESETS.find((known) => known === params.get('preset'))
  if (preset) {
    return { form: EMPTY_SEARCH, asked: { kind: 'preset', preset, page } }
  }
  const crew = readId(params.get('crew'))
  const from = params.get('from') ?? ''
  const to = params.get('to') ?? ''
  const dates = areDates(from, to)
  const form: SearchForm = {
    by: SEARCH_BY.find((known) => known === params.get('by')) ?? 'requestId',
    value: (params.get('value') ?? '').trim().slice(0, HUB_MAX_SEARCH),
    crew: crew ? { id: crew, name: '', code: '' } : null,
    serviceType: readId(params.get('service')),
    clinicId: readId(params.get('clinic')),
    status: [...HUB_STATUS_GROUPS, ...HUB_STATUSES].find((known) => known === params.get('status')) ?? '',
    from: dates ? from : '',
    to: dates ? to : '',
    mine: params.get('mine') === '1',
  }
  return { form, asked: searchProblem(form) ? null : { kind: 'search', form, page } }
}

/** The address's query for what was asked. No leading `?`. */
export function writeSearch(asked: Asked): string {
  const params = new URLSearchParams()
  if (asked?.kind === 'preset') {
    params.set('preset', asked.preset)
  } else if (asked) {
    const { form } = asked
    if (form.value.trim()) {
      params.set('by', form.by)
      params.set('value', form.value.trim())
    }
    if (form.crew) params.set('crew', String(form.crew.id))
    if (form.serviceType) params.set('service', String(form.serviceType))
    if (form.clinicId) params.set('clinic', String(form.clinicId))
    if (form.status) params.set('status', form.status)
    if (form.from) params.set('from', form.from)
    if (form.to) params.set('to', form.to)
    if (form.mine) params.set('mine', '1')
  }
  if (asked && asked.page > 1) params.set('page', String(asked.page))
  return params.toString()
}

/** What the result card shows for an answer: one request with its preview, a list to choose from, or nothing found. */
export type SearchOutcome =
  | { kind: 'match'; request: TrackingItem; match: TrackingMatch }
  | { kind: 'list'; list: Omit<TrackingSearchResult, 'match'> }
  | { kind: 'none' }

export function outcomeOf(answer: Omit<TrackingSearchResult, 'match'> & { match?: TrackingMatch | null }): SearchOutcome {
  if (answer.total === 0) {
    return { kind: 'none' }
  }
  const [request] = answer.items
  return answer.match && request ? { kind: 'match', request, match: answer.match } : { kind: 'list', list: answer }
}
