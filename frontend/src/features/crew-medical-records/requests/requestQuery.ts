import type { Query } from '../services/recordsHttp.ts'
import { REQUEST_KINDS, REQUEST_VIEWS, type RecordRequestRow, type ReassignInput, type RequestKind, type RequestView } from './types.ts'

// The page's state, kept in its address, and the reassign form. Pure.

export type RequestQuery = {
  view: RequestView
  kind: RequestKind | ''
  reason: string
  assigneeId: number | null
  /** An id, `none`, or ''. */
  vessel: string
  overdue: boolean
  q: string
  page: number
  /** The update request a notice is about: its row is marked. */
  markedId: number | null
}

export const PAGE_SIZE = 20
export const NO_VESSEL = 'none'

const id = (text: string | null) => (text && /^[1-9]\d{0,8}$/.test(text) ? Number(text) : null)

/** Anything unknown falls back, so an old or hand-edited link still opens a valid list. */
export function readRequestQuery(search: string): RequestQuery {
  const params = new URLSearchParams(search)
  const q = (params.get('q') ?? '').trim()
  const vessel = params.get('vessel')
  const reason = params.get('reason') ?? ''
  return {
    view: REQUEST_VIEWS.find((known) => known === params.get('view')) ?? 'mine',
    kind: REQUEST_KINDS.find((known) => known === params.get('kind')) ?? '',
    reason: /^[a-z][a-z-]{0,39}$/.test(reason) ? reason : '',
    assigneeId: id(params.get('assignee')),
    vessel: vessel === NO_VESSEL ? NO_VESSEL : String(id(vessel) ?? ''),
    overdue: params.get('overdue') === 'true',
    // The API takes 2 to 100 characters.
    q: q.length >= 2 ? q.slice(0, 100) : '',
    page: id(params.get('page')) ?? 1,
    markedId: id(params.get('request')),
  }
}

/** The address's query, without what is at its default. No leading `?`. */
export function writeRequestQuery(query: RequestQuery): string {
  const params = new URLSearchParams()
  if (query.view !== 'mine') params.set('view', query.view)
  if (query.kind) params.set('kind', query.kind)
  if (query.reason) params.set('reason', query.reason)
  if (query.assigneeId) params.set('assignee', String(query.assigneeId))
  if (query.vessel) params.set('vessel', query.vessel)
  if (query.overdue) params.set('overdue', 'true')
  if (query.q) params.set('q', query.q)
  if (query.page > 1) params.set('page', String(query.page))
  if (query.markedId) params.set('request', String(query.markedId))
  return params.toString()
}

/** What the API is asked. */
export const listParameters = (query: RequestQuery): Query => ({
  view: query.view,
  kind: query.kind || undefined,
  reason: query.reason || undefined,
  assignee: query.assigneeId,
  vessel: query.vessel || undefined,
  overdue: query.overdue ? 'true' : undefined,
  q: query.q || undefined,
  page: query.page,
  pageSize: PAGE_SIZE,
})

/** A view without filters. */
export const showView = (view: RequestView, overdue = false): RequestQuery => ({ ...readRequestQuery(''), view, overdue })

export const hasFilters = ({ kind, reason, assigneeId, vessel, overdue, q }: RequestQuery) => Boolean(kind || reason || assigneeId || vessel || overdue || q)

export type ReassignForm = { assigneeUserId: string; dueDate: string }
export type ReassignErrors = { assigneeUserId?: 'missing'; dueDate?: 'passed' }

export const reassignForm = (row: RecordRequestRow): ReassignForm => ({ assigneeUserId: row.assignee ? String(row.assignee.id) : '', dueDate: row.dueOn ?? '' })

export const isUnchanged = (form: ReassignForm, row: RecordRequestRow) => {
  const before = reassignForm(row)
  return form.assigneeUserId === before.assigneeUserId && form.dueDate === before.dueDate
}

/** The input, or what is wrong. A date that has passed may stay, but not be chosen. The server checks it all again. */
export function readReassignForm(form: ReassignForm, row: RecordRequestRow, today: string): { input: ReassignInput } | { errors: ReassignErrors } {
  const errors: ReassignErrors = {
    ...(form.assigneeUserId ? {} : { assigneeUserId: 'missing' as const }),
    ...(form.dueDate && form.dueDate < today && form.dueDate !== row.dueOn ? { dueDate: 'passed' as const } : {}),
  }
  return Object.keys(errors).length > 0
    ? { errors }
    : { input: { assigneeUserId: Number(form.assigneeUserId), dueDate: form.dueDate || null, version: row.version } }
}
