import { requestJson } from '../../services/http.ts'
import type { ApprovalsDashboard } from '../types.ts'
import { APPROVALS_BASE } from './approvalsQueue.ts'

/** The tiles (decision 10). The server keeps them for a minute; `fresh` counts them now, after a decision. */
export interface ApprovalsDashboardService {
  get(fresh: boolean, signal?: AbortSignal): Promise<ApprovalsDashboard>
}

export const apiApprovalsDashboardService: ApprovalsDashboardService = {
  get: (fresh, signal) => requestJson<ApprovalsDashboard>('/dashboard', { base: APPROVALS_BASE, query: { fresh: fresh ? 'true' : undefined }, signal }),
}
