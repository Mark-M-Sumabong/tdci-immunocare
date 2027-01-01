import { isValidRange, readRecordsQuery, trendDates, writeRecordsQuery, type RecordRange } from '../hub/recordsQuery.ts'
import { COMPLIANCE_CATEGORIES, MAX_NOTES, MAX_REVIEWERS, type ComplianceCategory, type ComplianceScope } from './types.ts'

// The report's state, kept in its address. Pure. Only ids, codes and dates; never a name.

export type ComplianceQuery = {
  range: RecordRange
  /** Set with `custom` only. */
  from: string
  to: string
  /** An id, `none` for crew without a vessel, or ''. */
  vessel: string
  certificate: string
  clinicId: number | null
  category: ComplianceCategory | ''
  /** The at-risk list's. */
  page: number
  /** The crew member whose compliance is shown. */
  crewId: number | null
}

export const NO_VESSEL = 'none'

/** Anything unknown falls back, so an old or hand-edited link still opens a valid report. */
export function readComplianceQuery(search: string, today: string): ComplianceQuery {
  const params = new URLSearchParams(search)
  // The hub reads the same parameters the same way.
  const { range, from, to, vesselId, certificate, page, crewId } = readRecordsQuery(search, today)
  const clinic = params.get('clinic') ?? ''
  const category = params.get('category')
  return {
    range,
    from,
    to,
    vessel: params.get('vessel') === NO_VESSEL ? NO_VESSEL : vesselId ? String(vesselId) : '',
    certificate,
    clinicId: /^[1-9]\d{0,8}$/.test(clinic) ? Number(clinic) : null,
    category: COMPLIANCE_CATEGORIES.find((known) => known === category) ?? '',
    page,
    crewId,
  }
}

/** The address's query, without what is at its default. No leading `?`. */
export function writeComplianceQuery(query: ComplianceQuery): string {
  const params = new URLSearchParams(
    writeRecordsQuery({
      ...readRecordsQuery('', '2000-01-01'),
      range: query.range,
      from: query.from,
      to: query.to,
      certificate: query.certificate,
      page: query.page,
      crewId: query.crewId,
    }),
  )
  if (query.vessel) params.set('vessel', query.vessel)
  if (query.clinicId) params.set('clinic', String(query.clinicId))
  if (query.category) params.set('category', query.category)
  return params.toString()
}

/** What the API is asked, and what a review or a share keeps. */
export function scopeOf(query: ComplianceQuery, today: string): ComplianceScope {
  const scope: ComplianceScope = { ...trendDates(query, today) }
  if (query.vessel) scope.vessel = query.vessel
  if (query.certificate) scope.certificateType = query.certificate
  if (query.clinicId) scope.clinic = query.clinicId
  if (query.category) scope.category = query.category
  return scope
}

/** The address of a stored scope. Its days are fixed: they are the ones somebody looked at. */
export function queryOf(scope: ComplianceScope, today: string): ComplianceQuery {
  const params = new URLSearchParams()
  const set = (key: string, value: string | number | null | undefined) => {
    if (value) params.set(key, String(value))
  }
  if (scope.from && scope.to && isValidRange(scope.from, scope.to, today)) {
    set('range', 'custom')
    set('from', scope.from)
    set('to', scope.to)
  }
  set('vessel', scope.vessel)
  set('certificate', scope.certificateType)
  set('clinic', scope.clinic)
  set('category', scope.category)
  return readComplianceQuery(params.toString(), today)
}

export const hasScope = (query: ComplianceQuery) => Boolean(query.vessel || query.certificate || query.clinicId || query.category || query.range !== '30d')

/** Everything at its default; the open crew member too, because they may not be shown any more. */
export const resetQuery = (today: string) => readComplianceQuery('', today)

// ---- Schedule Review ----

export type ReviewForm = { dueOn: string; reviewers: string[]; notes: string }
export type ReviewErrors = { dueOn?: 'dueOn'; reviewers?: 'reviewers'; notes?: 'notes' }

export const EMPTY_REVIEW: ReviewForm = { dueOn: '', reviewers: [], notes: '' }

/** The answers, or the names of the wrong ones. */
export function readReviewForm(form: ReviewForm, today: string): { errors: ReviewErrors } | { input: { dueOn: string; reviewerIds: number[]; notes: string | null } } {
  const errors: ReviewErrors = {
    ...(/^\d{4}-\d{2}-\d{2}$/.test(form.dueOn) && form.dueOn >= today ? {} : { dueOn: 'dueOn' as const }),
    ...(form.reviewers.length > 0 && form.reviewers.length <= MAX_REVIEWERS ? {} : { reviewers: 'reviewers' as const }),
    ...(form.notes.trim().length <= MAX_NOTES ? {} : { notes: 'notes' as const }),
  }
  return Object.keys(errors).length > 0 ? { errors } : { input: { dueOn: form.dueOn, reviewerIds: form.reviewers.map(Number), notes: form.notes.trim() || null } }
}
