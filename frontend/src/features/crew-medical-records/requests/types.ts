import type { components } from '../../../api/generated/schema.d.ts'

type ApiSchemas = components['schemas']

export const REQUEST_VIEWS = ['mine', 'open', 'closed'] as const
export type RequestView = (typeof REQUEST_VIEWS)[number]

export const REQUEST_KINDS = ['request', 'update'] as const
export type RequestKind = (typeof REQUEST_KINDS)[number]

export type RequestStatus = 'draft' | 'open' | 'waiting' | 'done' | 'rejected' | 'cancelled'

/** One update request or record update (record-requests.md, section 5). It never holds a value of a record. */
export type RecordRequestRow = Omit<ApiSchemas['RecordRequestRowView'], 'kind' | 'status' | 'about' | 'number' | 'subject' | 'changeType' | 'priority' | 'assignee'> & {
  kind: RequestKind
  status: RequestStatus
  /** A record update's; the API leaves these out of an update request. */
  about?: 'examination' | 'certificate'
  number?: string
  subject?: string
  changeType?: string
  priority?: string
  /** An update request's. */
  assignee?: { id: number; name: string }
}

export type RecordRequestList = { items: RecordRequestRow[]; total: number; page: number; pageSize: number }
export type RecordRequestOptions = ApiSchemas['RecordRequestOptionsView']

export type ReassignInput = { assigneeUserId: number; dueDate: string | null; version: number }
