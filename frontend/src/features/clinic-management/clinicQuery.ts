import { CLINIC_ATTENTION, CLINIC_PRESETS, CLINIC_STATUSES, type ClinicAttention, type ClinicFilters, type ClinicPreset, type ClinicStatus } from './types.ts'

// The directory's state, kept in its address. Pure.

export const DEFAULT_SORT = 'name'
export const PAGE_SIZE = 10
const MIN_SEARCH = 2
const MAX_SEARCH = 100
/** The API takes at most these. */
const MAX_CITY = 100
const MAX_CODE = 40

export type ClinicQuery = {
  /** As typed, trimmed; shorter than 2 characters it isn't sent. */
  q: string
  city: string
  serviceId: number | null
  accreditation: string
  status: ClinicStatus | ''
  attention: ClinicAttention | ''
  /** The tile that was clicked. */
  preset: ClinicPreset | ''
  sort: string
  page: number
  /** The clinic whose panel is open. */
  clinicId: number | null
}

const SORT = /^-?(name|city|status|nextOpen|booked|attention)$/

const known = <T extends string>(values: readonly T[], value: string | null): T | '' => values.find((v) => v === value) ?? ''
const readId = (value: string | null) => (value && /^[1-9]\d{0,8}$/.test(value) ? Number(value) : null)

/** Anything unknown falls back, so an old or hand-edited link still opens a valid list. */
export function readClinicQuery(search: string): ClinicQuery {
  const params = new URLSearchParams(search)
  const text = (key: string, max: number) => (params.get(key) ?? '').trim().slice(0, max)
  const sort = params.get('sort') ?? ''
  const page = Number(params.get('page'))
  return {
    q: text('q', MAX_SEARCH),
    city: text('city', MAX_CITY),
    serviceId: readId(params.get('service')),
    accreditation: text('accreditation', MAX_CODE),
    status: known(CLINIC_STATUSES, params.get('status')),
    attention: known(CLINIC_ATTENTION, params.get('attention')),
    preset: known(CLINIC_PRESETS, params.get('preset')),
    sort: SORT.test(sort) ? sort : DEFAULT_SORT,
    page: Number.isInteger(page) && page > 1 && page <= 1_000_000 ? page : 1,
    clinicId: readId(params.get('clinic')),
  }
}

/** The address's query, without what is at its default. No leading `?`. */
export function writeClinicQuery(query: ClinicQuery): string {
  const params = new URLSearchParams()
  const set = (key: string, value: string | number | null) => {
    if (value) params.set(key, String(value))
  }
  set('q', query.q.trim())
  set('city', query.city)
  set('service', query.serviceId)
  set('accreditation', query.accreditation)
  set('status', query.status)
  set('attention', query.attention)
  set('preset', query.preset)
  if (query.sort !== DEFAULT_SORT) set('sort', query.sort)
  if (query.page > 1) set('page', query.page)
  set('clinic', query.clinicId)
  return params.toString()
}

export function filtersOf(query: ClinicQuery): ClinicFilters {
  return {
    q: query.q.length >= MIN_SEARCH ? query.q : undefined,
    city: query.city || undefined,
    service: query.serviceId ?? undefined,
    accreditation: query.accreditation || undefined,
    status: query.status || undefined,
    attention: query.attention || undefined,
    preset: query.preset || undefined,
  }
}

/** Resets the list's filters; its order stays. */
export function clearFilters(query: ClinicQuery): ClinicQuery {
  return { ...query, q: '', city: '', serviceId: null, accreditation: '', status: '', attention: '', preset: '', page: 1 }
}

/** A tile counts every clinic, so applying it drops the other filters. The one shown now is taken away again. */
export function applyPreset(query: ClinicQuery, preset: ClinicPreset): ClinicQuery {
  return { ...clearFilters(query), preset: query.preset === preset ? '' : preset }
}

export function hasFilters(query: ClinicQuery): boolean {
  return Object.values({ ...filtersOf(query), q: query.q }).some(Boolean)
}
