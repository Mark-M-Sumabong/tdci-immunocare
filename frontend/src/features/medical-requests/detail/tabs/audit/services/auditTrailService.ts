import { requestJson } from '../../../../services/http.ts'
import { AUDIT_PAGE_SIZE, type AuditListQuery, type AuditPage } from '../types.ts'

/**
 * GET /api/medical-requests/{id}/audit (section 18.2): one page of the journal, newest first, rendered for the viewer.
 * Rejects with ApiProblem: 'not-found' without ViewAuditTrail, for a draft or for a request the viewer can't open;
 * 'validation' (400) for a category this viewer can't filter by or a reversed date range. Every read is access-logged.
 */
export interface AuditTrailService {
  list(id: number, query: AuditListQuery, signal?: AbortSignal): Promise<AuditPage>
}

export const apiAuditTrailService: AuditTrailService = {
  list: (id, query, signal) =>
    requestJson<AuditPage>(`/${id}/audit`, {
      signal,
      query: {
        category: query.category,
        from: query.from,
        to: query.to,
        q: query.search,
        page: query.page > 1 ? query.page : undefined,
        pageSize: AUDIT_PAGE_SIZE,
      },
    }),
}

// TODO(pdf): a server-side audit report (`GET /{id}/audit-report.pdf`) stays postponed (A7); the footer prints the tab.
