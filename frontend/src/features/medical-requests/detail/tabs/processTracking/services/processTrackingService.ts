import { requestJson } from '../../../../services/http.ts'
import type { ProcessTrackingTabData } from '../types.ts'

/**
 * The Process Tracking tab's data (medical-request-detail.md, section 15.3). Rejects with ApiProblem as the other tabs
 * do: 'not-found' for a request the viewer can't open (or a draft), 'forbidden' without medical-requests.view. The API
 * writes the access log once per page load (D9), so refreshing doesn't add entries.
 */
export interface ProcessTrackingService {
  get(id: number, signal?: AbortSignal): Promise<ProcessTrackingTabData>
}

export const apiProcessTrackingService: ProcessTrackingService = {
  get: (id, signal) => requestJson<ProcessTrackingTabData>(`/${id}/process-tracking`, { signal }),
}

// TODO(pdf): a server-side Process Report (`GET /{id}/process-report.pdf`) stays postponed (decision 6, D7); the
// footer's Download Process Report (PDF) prints the tab.
