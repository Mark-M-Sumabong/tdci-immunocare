import { requestJson } from '../../services/http.ts'
import type {
  AcknowledgementSource,
  ChangeReasons,
  ChangeRequest,
  ChangeRequestChange,
  ChangeRequestKind,
  ChangeRequestList,
} from './types.ts'

const API_BASE = '/api'

/**
 * Change requests and the approval of their steps (medical-request-actions.md, section 11). Failures reject with
 * ApiProblem: 'validation' (field errors), 'forbidden' (code 'own-change-request', 'not-approver' or 'not-yours'),
 * 'not-found', or 'conflict' with its code. The commands that take an `idempotencyKey` (a UUID) answer the first result
 * again when it is resent, instead of acting twice.
 */
export interface ChangeRequestService {
  /** The request's change requests of one kind, newest first. Drafts are their author's only. */
  list(requestId: number, kind: ChangeRequestKind, signal?: AbortSignal): Promise<ChangeRequestList>
  get(changeRequestId: number, signal?: AbortSignal): Promise<ChangeRequest>
  /** Withdraws a draft or a pending change request; `version` is the change request's. */
  withdraw(changeRequestId: number, version: number): Promise<ChangeRequestChange>
  /** Decides the active step; `version` is the approval's. */
  approve(instanceId: number, level: number, input: { version: number; note: string | null }, idempotencyKey: string): Promise<ChangeRequestChange>
  reject(
    instanceId: number,
    level: number,
    input: { version: number; reasonCode: string | null; note: string | null },
    idempotencyKey: string,
  ): Promise<ChangeRequestChange>
  acknowledge(
    instanceId: number,
    level: number,
    input: { version: number; source: AcknowledgementSource | null; contactId: number | null; note: string | null },
    idempotencyKey: string,
  ): Promise<ChangeRequestChange>
  /** A reason list, active reasons in order. */
  reasons(set: 'edit' | 'escalation' | 'rejection', signal?: AbortSignal): Promise<ChangeReasons>
}

const decide = (instanceId: number, level: number, decision: string, body: unknown, idempotencyKey: string) =>
  requestJson<ChangeRequestChange>(`/approvals/${instanceId}/steps/${level}/${decision}`, {
    base: API_BASE,
    method: 'POST',
    body,
    headers: { 'Idempotency-Key': idempotencyKey },
  })

export const apiChangeRequestService: ChangeRequestService = {
  list: (requestId, kind, signal) => requestJson<ChangeRequestList>(`/${requestId}/change-requests`, { query: { kind }, signal }),
  get: (changeRequestId, signal) => requestJson<ChangeRequest>(`/change-requests/${changeRequestId}`, { base: API_BASE, signal }),
  withdraw: (changeRequestId, version) =>
    requestJson<ChangeRequestChange>(`/change-requests/${changeRequestId}/withdraw`, { base: API_BASE, method: 'POST', body: { version } }),
  approve: (instanceId, level, input, key) => decide(instanceId, level, 'approve', input, key),
  reject: (instanceId, level, input, key) => decide(instanceId, level, 'reject', input, key),
  acknowledge: (instanceId, level, input, key) => decide(instanceId, level, 'acknowledge', input, key),
  reasons: (set, signal) => requestJson<ChangeReasons>(`/change-reasons/${set}`, { base: API_BASE, signal }),
}
