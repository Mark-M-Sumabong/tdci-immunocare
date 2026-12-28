import { requestJson } from '../../services/http.ts'
import type { ApprovalInfo, ApprovalSummary } from '../types.ts'

/** What the preview says about a new request's approval. */
export interface ApprovalSummaryService {
  /** The checklist and the suggestion; refused for anyone who couldn't decide the request now. */
  summary(requestId: number, signal?: AbortSignal): Promise<ApprovalSummary>
  /** Status, time left, who can approve, and the decision. */
  info(requestId: number, signal?: AbortSignal): Promise<ApprovalInfo>
}

export const apiApprovalSummaryService: ApprovalSummaryService = {
  summary: (id, signal) => requestJson<ApprovalSummary>(`/${id}/approval/summary`, { signal }),
  info: (id, signal) => requestJson<ApprovalInfo>(`/${id}/approval`, { signal }),
}
