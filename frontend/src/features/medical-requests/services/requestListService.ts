import type { ApprovalsCounts, RequestList, RequestListQuery } from '../types/requestList.ts'
import { requestJson } from './http.ts'

/** The request lists: My Requests (medical-request-list.md) and the approvals queue (medical-request-approvals.md). */
export interface RequestListService {
  /** One page of My Requests; throws ApiProblem 'validation' for bad parameters and 'forbidden' without medical-requests.view. */
  list(query: RequestListQuery, signal?: AbortSignal): Promise<RequestList>
  /** One page of the approvals queue; also 'forbidden' without medical-requests.approve. */
  approvals(query: Omit<RequestListQuery, 'scope' | 'status'>, signal?: AbortSignal): Promise<RequestList<ApprovalsCounts>>
}

export const apiRequestListService: RequestListService = {
  list: (query, signal) =>
    requestJson<RequestList>('', {
      query: {
        scope: query.scope ?? 'mine',
        status: query.status,
        search: query.search?.trim() || undefined,
        sort: query.sort,
        page: query.page,
        pageSize: query.pageSize,
      },
      signal,
    }),
  approvals: (query, signal) =>
    requestJson<RequestList<ApprovalsCounts>>('', {
      query: {
        scope: 'approvals',
        priority: query.priority,
        search: query.search?.trim() || undefined,
        sort: query.sort,
        page: query.page,
        pageSize: query.pageSize,
      },
      signal,
    }),
}
