import { requestJson, requestNoContent } from '../../services/http.ts'
import type {
  ClarificationInput,
  ClarificationOptions,
  ClarificationSaved,
  ClarificationsDashboard,
  ClarificationsList,
  ClarificationsListQuery,
  RequestClarifications,
} from '../types.ts'
import { APPROVALS_BASE } from './approvalsQueue.ts'

/**
 * Clarifications about new requests (medical-request-actions.md, Part 3, section 20). The texts are in the
 * conversation, never here. Each command takes an Idempotency-Key: the same key never asks or answers twice.
 */
export interface ClarificationsService {
  /** One page of a tab, logged with the crew members on it. */
  list(query: ClarificationsListQuery, signal?: AbortSignal): Promise<ClarificationsList>
  /** The figures, kept for a minute by the server; `fresh` counts them now. */
  dashboard(fresh: boolean, signal?: AbortSignal): Promise<ClarificationsDashboard>
  /** The request's rounds and what changed in each, for anyone who can open it. */
  ofRequest(requestId: number, signal?: AbortSignal): Promise<RequestClarifications>
  /** What the Send dialog offers, with the user's own draft. */
  options(requestId: number, signal?: AbortSignal): Promise<ClarificationOptions>
  /** One draft per request and user; it may be incomplete. */
  saveDraft(requestId: number, input: ClarificationInput): Promise<ClarificationSaved>
  discardDraft(requestId: number): Promise<void>
  /** `version` is the request's. */
  send(requestId: number, input: ClarificationInput & { version: number }, idempotencyKey: string): Promise<ClarificationSaved>
  /** `version` is the clarification's own. Without a message, the request must have been revised since the question. */
  respond(
    requestId: number,
    clarificationId: number,
    input: { version: number; message: string | null; attachmentIds: number[] },
    idempotencyKey: string,
  ): Promise<ClarificationSaved>
  withdraw(requestId: number, clarificationId: number, version: number, idempotencyKey: string): Promise<ClarificationSaved>
}

const keyed = (idempotencyKey: string) => ({ 'Idempotency-Key': idempotencyKey })

export const apiClarificationsService: ClarificationsService = {
  list: (query, signal) => requestJson<ClarificationsList>('/clarifications', { base: APPROVALS_BASE, query, signal }),
  dashboard: (fresh, signal) =>
    requestJson<ClarificationsDashboard>('/clarifications/dashboard', { base: APPROVALS_BASE, query: { fresh: fresh ? 'true' : undefined }, signal }),
  ofRequest: (id, signal) => requestJson<RequestClarifications>(`/${id}/clarifications`, { signal }),
  options: (id, signal) => requestJson<ClarificationOptions>(`/${id}/clarifications/options`, { signal }),
  saveDraft: (id, input) => requestJson<ClarificationSaved>(`/${id}/clarifications/draft`, { method: 'PUT', body: input }),
  discardDraft: (id) => requestNoContent(`/${id}/clarifications/draft`, { method: 'DELETE' }),
  send: (id, input, key) => requestJson<ClarificationSaved>(`/${id}/clarifications`, { method: 'POST', body: input, headers: keyed(key) }),
  respond: (id, clarificationId, input, key) =>
    requestJson<ClarificationSaved>(`/${id}/clarifications/${clarificationId}/respond`, { method: 'POST', body: input, headers: keyed(key) }),
  withdraw: (id, clarificationId, version, key) =>
    requestJson<ClarificationSaved>(`/${id}/clarifications/${clarificationId}/withdraw`, { method: 'POST', body: { version }, headers: keyed(key) }),
}
