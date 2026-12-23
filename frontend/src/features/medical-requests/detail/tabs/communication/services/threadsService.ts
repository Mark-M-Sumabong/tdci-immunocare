import { requestJson } from '../../../../services/http.ts'
import type { CommunicationChange, CreateThreadInput, ThreadsData, UpdateThreadInput } from '../types.ts'
import { API_BASE } from './shared.ts'

/**
 * The request's threads (section 19.1). `list` needs ViewCommunication: 404 without it, for a draft or a request the
 * viewer can't open. `create` and `update` need PostMessage (403 without it), and answer 409 `request-closed` when B8
 * refuses them on a closed request, and 409 `stale` for an old `version`.
 */
export interface ThreadsService {
  list(requestId: number, signal?: AbortSignal): Promise<ThreadsData>
  create(requestId: number, input: CreateThreadInput, idempotencyKey: string): Promise<CommunicationChange>
  update(threadId: number, input: UpdateThreadInput): Promise<CommunicationChange>
}

export const apiThreadsService: ThreadsService = {
  list: (requestId, signal) => requestJson<ThreadsData>(`/medical-requests/${requestId}/threads`, { base: API_BASE, signal }),
  create: (requestId, input, idempotencyKey) =>
    requestJson<CommunicationChange>(`/medical-requests/${requestId}/threads`, {
      base: API_BASE,
      method: 'POST',
      body: input,
      headers: { 'Idempotency-Key': idempotencyKey },
    }),
  update: (threadId, input) => requestJson<CommunicationChange>(`/threads/${threadId}`, { base: API_BASE, method: 'PATCH', body: input }),
}
