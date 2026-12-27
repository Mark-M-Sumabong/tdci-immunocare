import { requestJson } from '../../services/http.ts'
import type { RelatedActions } from '../types.ts'

/** Step 4: what the user can do on the request now, its latest activity and what to do next. */
export interface RelatedActionsService {
  get(id: number, signal?: AbortSignal): Promise<RelatedActions>
}

export const apiRelatedActionsService: RelatedActionsService = {
  get: (id, signal) => requestJson<RelatedActions>(`/${id}/tracking/actions`, { signal }),
}
