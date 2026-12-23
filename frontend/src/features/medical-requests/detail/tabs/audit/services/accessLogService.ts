import { requestJson } from '../../../../services/http.ts'
import type { AccessLogData } from '../types.ts'

/**
 * GET /api/medical-requests/{id}/access-log (section 18.4): who opened what, grouped per user, day and action, 10
 * groups a page. Needs ViewAccessLog ('not-found' without it), so the tab asks only when the viewer has it.
 */
export interface AccessLogService {
  page(id: number, page: number, signal?: AbortSignal): Promise<AccessLogData>
}

export const apiAccessLogService: AccessLogService = {
  page: (id, page, signal) => requestJson<AccessLogData>(`/${id}/access-log`, { signal, query: { page: page > 1 ? page : undefined } }),
}
