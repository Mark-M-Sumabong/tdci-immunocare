import { requestJson } from '../../../../services/http.ts'
import type { CommunicationChange, OutgoingKind } from '../types.ts'
import { API_BASE } from './shared.ts'

const PATHS: Record<OutgoingKind, string> = {
  crew: 'updates/crew',
  approver: 'notify-approver',
  broadcast: 'broadcast',
}

/**
 * The three outgoing updates (B6): each posts to its thread (created on first use) and queues an outbox event.
 * Approvers and the team are notified in the app; an update to crew shows "Queued", because nothing can reach crew yet. They need SendExternalUpdate (403), and are refused with 409
 * `request-closed` on a closed request (B8).
 */
export interface OutgoingUpdatesService {
  send(requestId: number, kind: OutgoingKind, body: string, idempotencyKey: string): Promise<CommunicationChange>
}

export const apiOutgoingUpdatesService: OutgoingUpdatesService = {
  send: (requestId, kind, body, idempotencyKey) =>
    requestJson<CommunicationChange>(`/medical-requests/${requestId}/${PATHS[kind]}`, {
      base: API_BASE,
      method: 'POST',
      body: { body },
      headers: { 'Idempotency-Key': idempotencyKey },
    }),
}
