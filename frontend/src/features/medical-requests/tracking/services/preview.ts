import { requestJson } from '../../services/http.ts'
import type { PreviewTab, RequestPreview } from '../types.ts'

/** The side preview (section 4.2). Opening it counts as viewing the request. */
export interface RequestPreviewService {
  /** Throws ApiProblem 'not-found' for a request the user can't open, as for one that doesn't exist. */
  get(id: number, tab: PreviewTab, signal?: AbortSignal): Promise<RequestPreview>
}

export const apiRequestPreviewService: RequestPreviewService = {
  get: (id, tab, signal) => requestJson<RequestPreview>(`/${id}/preview`, { query: { tab }, signal }),
}
