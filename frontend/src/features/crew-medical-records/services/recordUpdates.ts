import type {
  NextReview,
  RecordUpdate,
  SavedUpdateStep,
  UpdateApprovals,
  UpdateOptions,
  UpdateStart,
  UpdateSubmitted,
  UpdateValues,
} from '../actions/recordUpdate/types.ts'
import { UPLOAD_TIMEOUT_MS } from '../../medical-requests/services/http.ts'
import { recordsBlob, recordsDone, recordsJson } from './recordsHttp.ts'

/** Record updates (E2). Every change answers the whole update with its new version. */
export interface RecordUpdatesService {
  options(crewId: number, signal?: AbortSignal): Promise<UpdateOptions>
  /** Answers the user's open draft for this crew member when there is one, whatever it is about. */
  start(crewId: number, input: UpdateStart, signal?: AbortSignal): Promise<RecordUpdate>
  get(id: number, signal?: AbortSignal): Promise<RecordUpdate>
  /** `complete: false` keeps a step with required fields still empty (Save as Draft). */
  saveStep(id: number, step: SavedUpdateStep, version: number, values: UpdateValues, complete: boolean): Promise<RecordUpdate>
  discard(id: number): Promise<void>
  /** Without a document type it is the certificate's own file, in place of an earlier one. */
  addDocument(id: number, file: File, documentTypeId: number | null): Promise<RecordUpdate>
  removeDocument(id: number, documentId: number): Promise<RecordUpdate>
  document(id: number, documentId: number, disposition: 'inline' | 'attachment', signal?: AbortSignal): Promise<Blob>
  /** `key` is the attempt's: a retry after no answer never submits twice. */
  submit(id: number, version: number, key: string): Promise<UpdateSubmitted>
  withdraw(id: number, version: number): Promise<RecordUpdate>
  approve(id: number, version: number, note: string | null, key: string): Promise<RecordUpdate>
  reject(id: number, version: number, reasonCode: string, note: string | null, key: string): Promise<RecordUpdate>
  approvals(view: 'pending' | 'decided', signal?: AbortSignal): Promise<UpdateApprovals>
  /** Null clears the date. `version` is null when no review was ever set. */
  setNextReview(crewId: number, date: string | null, version: number | null): Promise<NextReview>
}

const FILE_TIMEOUT_MS = 60_000
const post = <T>(path: string, body: unknown, key?: string) =>
  recordsJson<T>(path, { method: 'POST', body, headers: key ? { 'Idempotency-Key': key } : undefined })

export const apiRecordUpdatesService: RecordUpdatesService = {
  options: (crewId, signal) => recordsJson<UpdateOptions>(`/${crewId}/record-updates/options`, { signal }),
  start: (crewId, input, signal) => recordsJson<RecordUpdate>(`/${crewId}/record-updates`, { method: 'POST', body: input, signal }),
  get: (id, signal) => recordsJson<RecordUpdate>(`/record-updates/${id}`, { signal }),
  saveStep: (id, step, version, values, complete) =>
    recordsJson<RecordUpdate>(`/record-updates/${id}`, { method: 'PATCH', body: { step, version, values, complete } }),
  discard: (id) => recordsDone(`/record-updates/${id}`, { method: 'DELETE' }),
  addDocument: (id, file, documentTypeId) => {
    const form = new FormData()
    form.set('file', file)
    if (documentTypeId !== null) form.set('documentTypeId', String(documentTypeId))
    return recordsJson<RecordUpdate>(`/record-updates/${id}/documents`, { method: 'POST', body: form, timeoutMs: UPLOAD_TIMEOUT_MS })
  },
  removeDocument: (id, documentId) => recordsJson<RecordUpdate>(`/record-updates/${id}/documents/${documentId}`, { method: 'DELETE' }),
  document: (id, documentId, disposition, signal) =>
    recordsBlob(`/record-updates/${id}/documents/${documentId}/content`, { query: { disposition }, signal, timeoutMs: FILE_TIMEOUT_MS }),
  submit: (id, version, key) => post<UpdateSubmitted>(`/record-updates/${id}/submit`, { version, confirmed: true }, key),
  withdraw: (id, version) => post<RecordUpdate>(`/record-updates/${id}/withdraw`, { version }),
  approve: (id, version, note, key) => post<RecordUpdate>(`/record-updates/${id}/approve`, { version, reasonCode: null, note }, key),
  reject: (id, version, reasonCode, note, key) => post<RecordUpdate>(`/record-updates/${id}/reject`, { version, reasonCode, note }, key),
  approvals: (view, signal) => recordsJson<UpdateApprovals>('/record-updates/approvals', { query: { view }, signal }),
  setNextReview: (crewId, date, version) => recordsJson<NextReview>(`/${crewId}/next-review`, { method: 'PUT', body: { date, version } }),
}
