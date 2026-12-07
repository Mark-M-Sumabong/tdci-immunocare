import type { ContentDisposition, RequestFrame, RequestOverview } from '../types/requestDetail.ts'
import { UPLOAD_TIMEOUT_MS, requestBlob, requestJson } from './http.ts'

/**
 * The Request Full Details page (medical-request-detail.md, section 3). Failures reject with ApiProblem:
 * 'not-found' for anything the viewer can't open (another user's or client's request, an unknown id), 'forbidden'
 * without medical-requests.view, 'unavailable' otherwise. The API writes the access log (decision 7).
 */
export interface RequestDetailService {
  /** The page frame, or a reference to open the caller's own draft in the wizard. */
  frame(id: number, signal?: AbortSignal): Promise<RequestFrame>
  /** The Overview tab. Call it after the frame, so the frame's access-log entry exists first. */
  overview(id: number, signal?: AbortSignal): Promise<RequestOverview>
  /** A document included at submission. Every call is audited as a view or a download. */
  documentContent(id: number, attachmentId: number, disposition: ContentDisposition, signal?: AbortSignal): Promise<Blob>
}

export const apiRequestDetailService: RequestDetailService = {
  frame: (id, signal) => requestJson<RequestFrame>(`/${id}`, { signal }),
  overview: (id, signal) => requestJson<RequestOverview>(`/${id}/overview`, { signal }),
  documentContent: (id, attachmentId, disposition, signal) =>
    requestBlob(`/${id}/documents/${attachmentId}/content`, { query: { disposition }, signal, timeoutMs: UPLOAD_TIMEOUT_MS }),
}
