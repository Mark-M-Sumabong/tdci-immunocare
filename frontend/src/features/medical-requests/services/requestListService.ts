import type { RequestList, RequestListQuery } from '../types/requestList.ts'
import { requestJson } from './http.ts'

/** The My Requests list (medical-request-list.md). */
export interface RequestListService {
  /** One page; throws ApiProblem 'validation' for bad parameters and 'forbidden' without medical-requests.view. */
  list(query: RequestListQuery, signal?: AbortSignal): Promise<RequestList>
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
}
