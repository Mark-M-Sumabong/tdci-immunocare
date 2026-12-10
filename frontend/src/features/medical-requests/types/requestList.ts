import type { IsoDate, MedicalRequestKind, MedicalRequestPriority, MedicalRequestStatus } from './medicalRequest.ts'
import type { SlaStatus } from './requestDetail.ts'

// The request lists, GET /api/medical-requests: My Requests (docs/architecture/medical-request-list.md, section 3)
// and the approvals queue (docs/architecture/medical-request-approvals.md, section 3).

/** Whose requests (L9, A1). `team` answers 400 until it is built. */
export type RequestListScope = 'mine' | 'approvals'

/** The status tabs (L5). */
export type RequestListStatus = 'all' | 'drafts' | 'active' | 'completed' | 'closed'

export const REQUEST_LIST_STATUSES: readonly RequestListStatus[] = ['all', 'drafts', 'active', 'completed', 'closed']

/** The order (L5): last changed first, newest submitted first (drafts last), or soonest target first. */
export type RequestListSort = 'updated' | 'requested' | 'target'

export const REQUEST_LIST_SORTS: readonly RequestListSort[] = ['updated', 'requested', 'target']

/** The approvals queue's tabs (A2). */
export type ApprovalsPriority = 'all' | 'critical' | 'urgent' | 'standard'

export const APPROVALS_PRIORITIES: readonly ApprovalsPriority[] = ['all', 'critical', 'urgent', 'standard']

/** The approvals queue's order (A3): Critical first then oldest, longest waiting first, or soonest target first. */
export type ApprovalsSort = 'priority' | 'waiting' | 'target'

export const APPROVALS_SORTS: readonly ApprovalsSort[] = ['priority', 'waiting', 'target']

/** The query; every field is optional on the wire. The search needs at least 2 characters. */
export type RequestListQuery = {
  scope?: RequestListScope
  /** My Requests only. */
  status?: RequestListStatus
  /** The approvals queue only. */
  priority?: ApprovalsPriority
  search?: string
  sort?: RequestListSort | ApprovalsSort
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
  priority: MedicalRequestPriority
  /** Who submitted it and the unit it is raised for; `name` is null for a draft. */
  requestedBy: { name: string | null; unit: string | null }
  /** Working days since submission, to one decimal; null unless Pending Approval. */
  waitingWorkingDays: number | null
}

export type RequestListCounts = Record<RequestListStatus, number>

/** The approvals queue's counts per tab (search applied), and the caller's own requests waiting for approval (A8). */
export type ApprovalsCounts = Record<ApprovalsPriority, number> & { ownPending: number }

export type RequestList<Counts = RequestListCounts> = {
  items: RequestListItem[]
  page: number
  pageSize: number
  hasMore: boolean
  /** Per tab, with the search applied. */
  counts: Counts
}
