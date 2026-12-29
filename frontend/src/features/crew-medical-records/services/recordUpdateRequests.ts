import type { RecordUpdateChange, RecordUpdateInput, RecordUpdateOptions } from '../types.ts'
import { recordsJson } from './recordsHttp.ts'

/** Request Record Update (decision 11). */
export interface RecordUpdateRequestService {
  options(signal?: AbortSignal): Promise<RecordUpdateOptions>
  /** `key` is the attempt's: a retry after no answer never asks twice. 409 `update-request-open` when one is open. */
  create(crewId: number, input: RecordUpdateInput, key: string): Promise<RecordUpdateChange>
  cancel(id: number, version: number): Promise<RecordUpdateChange>
  fulfil(id: number, version: number): Promise<RecordUpdateChange>
}

const close = (id: number, how: 'cancel' | 'fulfil', version: number) =>
  recordsJson<RecordUpdateChange>(`/update-requests/${id}/${how}`, { method: 'POST', body: { version } })

export const apiRecordUpdateRequestService: RecordUpdateRequestService = {
  options: (signal) => recordsJson<RecordUpdateOptions>('/update-request-options', { signal }),
  create: (crewId, input, key) =>
    recordsJson<RecordUpdateChange>(`/${crewId}/update-requests`, { method: 'POST', body: input, headers: { 'Idempotency-Key': key } }),
  cancel: (id, version) => close(id, 'cancel', version),
  fulfil: (id, version) => close(id, 'fulfil', version),
}
