import type { RecordRequestList, RecordRequestOptions, ReassignInput } from '../requests/types.ts'
import type { RecordUpdateChange } from '../types.ts'
import { recordsJson, type Query } from './recordsHttp.ts'

/** Record Requests (record-requests.md). Closing a request is the hub's own service. */
export interface RecordRequestsService {
  /** Logged: it names crew. */
  list(query: Query, signal?: AbortSignal): Promise<RecordRequestList>
  /** The counts and the filters' choices. */
  options(signal?: AbortSignal): Promise<RecordRequestOptions>
  /** 409 `stale-version` or `update-request-closed` when somebody else was first. */
  reassign(id: number, input: ReassignInput): Promise<RecordUpdateChange>
}

export const apiRecordRequestsService: RecordRequestsService = {
  list: (query, signal) => recordsJson<RecordRequestList>('/record-requests', { query, signal }),
  options: (signal) => recordsJson<RecordRequestOptions>('/record-requests/filters', { signal }),
  reassign: (id, input) => recordsJson<RecordUpdateChange>(`/update-requests/${id}/reassign`, { method: 'POST', body: input }),
}
