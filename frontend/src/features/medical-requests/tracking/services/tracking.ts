import { requestJson } from '../../services/http.ts'
import type { RequestTracking } from '../types.ts'

/** Step 2's view of one request. Each load counts as viewing it. */
export interface RequestTrackingService {
  /** Throws ApiProblem 'not-found' for a request the user can't open, as for one that doesn't exist. */
  get(id: number, signal?: AbortSignal): Promise<RequestTracking>
}

export const apiRequestTrackingService: RequestTrackingService = {
  get: (id, signal) => requestJson<RequestTracking>(`/${id}/tracking`, { signal }),
}
