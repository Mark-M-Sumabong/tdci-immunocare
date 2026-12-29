import type { RecordValidation } from '../create/types.ts'
import { recordsJson } from './recordsHttp.ts'

/** The server's checks over a whole draft (decision 8). They change nothing, and no file leaves ImmunoCare. */
export interface RecordValidationService {
  check(draftId: number, signal?: AbortSignal): Promise<RecordValidation>
}

export const apiRecordValidationService: RecordValidationService = {
  check: (draftId, signal) => recordsJson<RecordValidation>(`/drafts/${draftId}/validate`, { method: 'POST', signal }),
}
