import { requestJson } from '../../../../services/http.ts'
import type { CostTabData } from '../types.ts'

/**
 * The Cost & Coverage tab's data (medical-request-detail.md, section 17.3). Rejects with ApiProblem as the other tabs
 * do: 'not-found' without medical-requests.view-cost, for a draft or for a request the viewer can't open; 'forbidden'
 * without medical-requests.view. Every answer is written to the access log (Q-M3-1), so the tab loads only when asked.
 */
export interface CostService {
  get(id: number, signal?: AbortSignal): Promise<CostTabData>
}

export const apiCostService: CostService = {
  get: (id, signal) => requestJson<CostTabData>(`/${id}/cost-coverage`, { signal }),
}

// TODO(pdf): a server-side Cost Report stays postponed (C11); the footer's Download Cost Report (PDF) prints the tab.
