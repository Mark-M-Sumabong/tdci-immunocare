import type { IsoDate, MedicalRequestKind, MedicalRequestStatus } from './medicalRequest.ts'
import type { SlaStatus } from './requestDetail.ts'

// The My Requests list (docs/architecture/medical-request-list.md, section 3): GET /api/medical-requests.

/** Whose requests (L9). Only `mine` is built; `team` and `approvals` answer 400 until they are. */
export type RequestListScope = 'mine'

/** The status tabs (L5). */
export type RequestListStatus = 'all' | 'drafts' | 'active' | 'completed' | 'closed'

export const REQUEST_LIST_STATUSES: readonly RequestListStatus[] = ['all', 'drafts', 'active', 'completed', 'closed']

/** The order (L5): last changed first, newest submitted first (drafts last), or soonest target first. */
export type RequestListSort = 'updated' | 'requested' | 'target'

export const REQUEST_LIST_SORTS: readonly RequestListSort[] = ['updated', 'requested', 'target']

/** The query; every field is optional on the wire. The search needs at least 2 characters. */
export type RequestListQuery = {
  scope?: RequestListScope
  status?: RequestListStatus
  search?: string
  sort?: RequestListSort
  page?: number
  pageSize?: number
}

export const REQUEST_LIST_MIN_SEARCH = 2
export const REQUEST_LIST_PAGE_SIZE = 20

export type RequestListItem = {
  id: number
  /** A draft opens in the wizard; anything else on its detail page (L2). */
  isDraft: boolean
  /** The submission number, or the draft's request number. */
  number: string
  requestType: { kind: MedicalRequestKind; otherText: string | null }
  crew: { id: number; name: string; code: string }
  purpose: string
  vesselName: string | null
  status: MedicalRequestStatus
  /** Null until a clinic is chosen. `appointmentTime` is "HH:mm:ss". */
  clinic: { name: string; appointmentDate: IsoDate | null; appointmentTime: string | null } | null
  /** Null before approval and for rejected or cancelled requests. `remainingDays` is null once the clock stopped. */
  sla: { status: SlaStatus; remainingDays: number | null; overdue: boolean } | null
  requestedAt: string | null
  targetDate: IsoDate
  updatedAt: string
}

export type RequestListCounts = Record<RequestListStatus, number>

export type RequestList = {
  items: RequestListItem[]
  page: number
  pageSize: number
  hasMore: boolean
  /** Per tab, with the search applied. */
  counts: RequestListCounts
}
