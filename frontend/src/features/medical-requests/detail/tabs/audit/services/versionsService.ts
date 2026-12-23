import { requestJson } from '../../../../services/http.ts'
import type { VersionsData } from '../types.ts'

/** GET /api/medical-requests/{id}/versions (section 18.3): every version, newest first. Needs ViewAuditTrail. */
export interface VersionsService {
  list(id: number, signal?: AbortSignal): Promise<VersionsData>
}

export const apiVersionsService: VersionsService = {
  list: (id, signal) => requestJson<VersionsData>(`/${id}/versions`, { signal }),
}
