import type { DraftInput, DraftSaved, DraftView } from '../types/medicalRequest.ts'
import { requestJson } from './http.ts'

/**
 * The signed-in user's own medical request drafts. Failures reject with ApiProblem: 'validation' (field errors),
 * 'not-found' (missing or another user's draft) and 'conflict' (conflictCode 'stale-version' or 'not-a-draft').
 */
export interface DraftService {
  /** Creates a draft; the server gives it its request number. */
  create(input: DraftInput, signal?: AbortSignal): Promise<DraftSaved>
  /** Replaces every Step 1 field; `version` is the one the draft had when it was loaded or last saved. */
  update(id: number, input: DraftInput, version: number, signal?: AbortSignal): Promise<DraftSaved>
  get(id: number, signal?: AbortSignal): Promise<DraftView>
}

export const apiDraftService: DraftService = {
  create: (input, signal) => requestJson<DraftSaved>('/drafts', { method: 'POST', body: input, signal }),
  update: (id, input, version, signal) =>
    requestJson<DraftSaved>(`/drafts/${id}`, { method: 'PUT', body: { ...input, version }, signal }),
  get: (id, signal) => requestJson<DraftView>(`/drafts/${id}`, { signal }),
}
