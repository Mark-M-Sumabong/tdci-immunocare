import type { LinkableRequest, RecordCreated, RecordDraft, SavedStep, StepValues, WizardCrew, WizardMode, WizardOptions } from '../create/types.ts'
import { UPLOAD_TIMEOUT_MS } from '../../medical-requests/services/http.ts'
import { recordsDone, recordsJson } from './recordsHttp.ts'

export type CreateRecordInput = { version: number; confirmed: boolean; notes: string | null; fulfilUpdateRequestId: number | null }

/** The wizard's drafts (section 4). Every change answers the whole draft with its new version. Only its author can open one. */
export interface RecordDraftsService {
  options(signal?: AbortSignal): Promise<WizardOptions>
  searchCrew(text: string, page: number, signal?: AbortSignal): Promise<{ items: WizardCrew[]; hasMore: boolean }>
  /** Finalized medical requests of the crew member. */
  linkableRequests(crewId: number, text: string, signal?: AbortSignal): Promise<LinkableRequest[]>
  /** Answers the draft there is already for this crew member and mode, so asking twice starts one. */
  start(mode: WizardMode, crewId: number, entryId: number | null, signal?: AbortSignal): Promise<RecordDraft>
  get(id: number, signal?: AbortSignal): Promise<RecordDraft>
  /** `complete: false` keeps a step with required fields still empty (Save as Draft). */
  saveStep(id: number, step: SavedStep, version: number, values: StepValues, complete: boolean): Promise<RecordDraft>
  discard(id: number): Promise<void>
  addAttachment(id: number, file: File, documentTypeId: number, coverage: string | null): Promise<RecordDraft>
  removeAttachment(id: number, attachmentId: number): Promise<RecordDraft>
  /** `key` is the attempt's: a retry after no answer never creates a second record. */
  create(id: number, input: CreateRecordInput, key: string): Promise<RecordCreated>
}

export const apiRecordDraftsService: RecordDraftsService = {
  options: (signal) => recordsJson<WizardOptions>('/wizard-options', { signal }),
  searchCrew: (text, page, signal) => recordsJson<{ items: WizardCrew[]; hasMore: boolean }>('/crew-search', { query: { q: text, page }, signal }),
  linkableRequests: (crewId, text, signal) => recordsJson<LinkableRequest[]>('/linkable-requests', { query: { crewId, q: text }, signal }),
  start: (mode, crewId, entryId, signal) => recordsJson<RecordDraft>('/drafts', { method: 'POST', body: { mode, crewId, entryId }, signal }),
  get: (id, signal) => recordsJson<RecordDraft>(`/drafts/${id}`, { signal }),
  saveStep: (id, step, version, values, complete) =>
    recordsJson<RecordDraft>(`/drafts/${id}`, { method: 'PATCH', body: { step, version, values, complete } }),
  discard: (id) => recordsDone(`/drafts/${id}`, { method: 'DELETE' }),
  addAttachment: (id, file, documentTypeId, coverage) => {
    const form = new FormData()
    form.set('file', file)
    form.set('documentTypeId', String(documentTypeId))
    if (coverage) form.set('coverage', coverage)
    return recordsJson<RecordDraft>(`/drafts/${id}/attachments`, { method: 'POST', body: form, timeoutMs: UPLOAD_TIMEOUT_MS })
  },
  removeAttachment: (id, attachmentId) => recordsJson<RecordDraft>(`/drafts/${id}/attachments/${attachmentId}`, { method: 'DELETE' }),
  create: (id, input, key) =>
    recordsJson<RecordCreated>(`/drafts/${id}/create`, { method: 'POST', body: input, headers: { 'Idempotency-Key': key } }),
}
