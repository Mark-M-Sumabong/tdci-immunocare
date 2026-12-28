import { apiChangeRequestService, type ChangeRequestService } from '../../detail/actions/changeRequestService.ts'
import { apiRequestDetailService, type RequestDetailService } from '../../services/requestDetailService.ts'
import { apiRequestPreviewService, type RequestPreviewService } from '../../tracking/services/preview.ts'
import { apiApprovalsDashboardService, type ApprovalsDashboardService } from './approvalsDashboard.ts'
import { apiApprovalsQueueService, type ApprovalsQueueService } from './approvalsQueue.ts'
import { apiApprovalSummaryService, type ApprovalSummaryService } from './approvalSummary.ts'
import { apiBulkDecisionService, type BulkDecisionService } from './bulkDecisions.ts'

/** Everything the queue loads and sends, so a test or a demo can swap the API for mocks in one place. */
export type ApprovalsServices = {
  queue: ApprovalsQueueService
  dashboard: ApprovalsDashboardService
  approval: ApprovalSummaryService
  bulk: BulkDecisionService
  /** The hub's preview: the crew member and the request's steps. */
  preview: Pick<RequestPreviewService, 'get'>
  /** A change step's approval. */
  changes: Pick<ChangeRequestService, 'get'>
  /** One decision, and the documents: the request page's own. */
  requests: RequestDetailService
}

export const apiApprovalsServices: ApprovalsServices = {
  queue: apiApprovalsQueueService,
  dashboard: apiApprovalsDashboardService,
  approval: apiApprovalSummaryService,
  bulk: apiBulkDecisionService,
  preview: apiRequestPreviewService,
  changes: apiChangeRequestService,
  requests: apiRequestDetailService,
}
