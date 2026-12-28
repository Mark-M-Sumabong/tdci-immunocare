import type { ApiSchemas, Narrow } from '../../../api/apiTypes.ts'

// The Approvals queue's payloads (docs/architecture/medical-request-actions.md, Part 3, section 20), from the generated API types.

type Api = ApiSchemas

export const APPROVALS_TABS = ['pending', 'approved', 'rejected', 'escalated', 'all'] as const

export type ApprovalsTab = (typeof APPROVALS_TABS)[number]

/** What the user may do with an item now. `open-change`: a change step, decided on its own page (decision 4). */
export type ApprovalAction = 'approve' | 'reject' | 'escalate' | 'open-change'

export type ApprovalItem = Narrow<Api['ApprovalItemView'], { allowedActions: ApprovalAction[] }>
export type ApprovalItemStatus = Api['ApprovalItemStatus']
export type ApprovalsCounts = Api['ApprovalsCounts']
export type ApprovalTimeLeft = Api['ApprovalTimeLeft']
export type ApprovalsList = Omit<Api['ApprovalsListView'], 'items'> & { items: ApprovalItem[] }
export type ApprovalsFilterOptions = Api['ApprovalsFilterOptionsView']
export type ApprovalsDashboard = Api['ApprovalsDashboardView']
export type ApprovalSummary = Api['ApprovalSummaryView']
export type ApprovalCheck = Api['ApprovalCheckView']
export type ApprovalCheckState = Api['ApprovalCheckState']
export type ApprovalSuggestion = Api['ApprovalSuggestionView']
export type ApprovalInfo = Narrow<Api['ApprovalInfoView'], { allowedActions: ApprovalAction[] }>
export type BulkDecisionResult = Api['BulkDecisionView']
export type BulkItemResult = Api['BulkItemResult']

export type BulkAction = 'approve' | 'reject'

/** Empty values are left out of the request. */
export type ApprovalsListQuery = {
  tab: ApprovalsTab
  /** At least 2 characters. */
  q?: string
  /** A requesting unit. */
  department?: number | null
  serviceType?: number | null
  clinicId?: number | null
  /** A priority, or `urgent-or-critical`. */
  priority?: string
  /** Days of the decision in Approved and Rejected, else of the submission. */
  from?: string
  to?: string
  sort?: string
  page?: number
  pageSize?: number
}

/** The most requests one bulk action takes (decision 4). */
export const MAX_BULK = 25
