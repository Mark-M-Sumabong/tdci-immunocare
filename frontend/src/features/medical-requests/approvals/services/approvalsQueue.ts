import { requestJson } from '../../services/http.ts'
import type { ApprovalsFilterOptions, ApprovalsList, ApprovalsListQuery } from '../types.ts'

export const APPROVALS_BASE = '/api/approvals'

/** The queue's table. Every page read is logged with the crew members on it. */
export interface ApprovalsQueueService {
  list(query: ApprovalsListQuery, signal?: AbortSignal): Promise<ApprovalsList>
  /** The filters' choices: those of the requests the user can open. */
  filterOptions(signal?: AbortSignal): Promise<ApprovalsFilterOptions>
}

export const apiApprovalsQueueService: ApprovalsQueueService = {
  list: (query, signal) => requestJson<ApprovalsList>('/queue', { base: APPROVALS_BASE, query, signal }),
  filterOptions: (signal) => requestJson<ApprovalsFilterOptions>('/queue/filters', { base: APPROVALS_BASE, signal }),
}
