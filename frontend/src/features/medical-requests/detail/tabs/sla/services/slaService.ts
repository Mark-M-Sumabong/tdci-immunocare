import { requestJson } from '../../../../services/http.ts'
import type { SlaTabData } from '../types.ts'

/**
 * The SLA & Performance tab's data (medical-request-detail.md, section 16.4). Rejects with ApiProblem as the other tabs
 * do: 'not-found' for a request the viewer can't open (or a draft), 'forbidden' without medical-requests.view. The API
 * writes the access log once per page load (S8), so refreshing doesn't add entries.
 */
export interface SlaService {
  get(id: number, signal?: AbortSignal): Promise<SlaTabData>
}

export const apiSlaService: SlaService = {
  get: (id, signal) => requestJson<SlaTabData>(`/${id}/sla`, { signal }),
}

// TODO(pdf): a server-side SLA Report (`GET /{id}/sla-report.pdf`) stays postponed (decision 6, S10); the footer's
// Download SLA Report (PDF) prints the tab.
// TODO(sla-alerts): breach notifications and escalation are out of scope (section 16.5).
