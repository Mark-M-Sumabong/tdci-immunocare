import { requestJson } from '../../services/http.ts'
import type {
  AcknowledgementSource,
  CancellationPreview,
  ChangeReasons,
  ChangeRequest,
  ChangeRequestChange,
  ChangeRequestKind,
  ChangeRequestList,
  CreateChangeRequest,
  EditOptions,
  EditPayload,
  EditPreview,
  EscalationPreview,
  RescheduleOptions,
  ReschedulePayload,
  ReschedulePreview,
  UpdateChangeRequest,
} from './types.ts'

const API_BASE = '/api'

export type ChangeReasonSet = 'edit' | 'reschedule' | 'escalation' | 'cancellation' | 'reopen' | 'rejection'

/**
 * Change requests and the approval of their steps (medical-request-actions.md, section 11). Failures reject with
 * ApiProblem: 'validation' (field errors), 'forbidden' (code 'own-change-request', 'not-approver', 'not-yours' or 'not-recipient'),
 * 'not-found', or 'conflict' with its code. The commands that take an `idempotencyKey` (a UUID) answer the first result
 * again when it is resent, instead of acting twice.
 */
export interface ChangeRequestService {
  /** The request's change requests of one kind, newest first. Drafts are their author's only. */
  list(requestId: number, kind: ChangeRequestKind, signal?: AbortSignal): Promise<ChangeRequestList>
  get(changeRequestId: number, signal?: AbortSignal): Promise<ChangeRequest>
  /** What an edit would do, without saving anything; no payload describes the form. Refused as the edit would be. */
  previewEdit(requestId: number, payload: EditPayload | null, signal?: AbortSignal): Promise<EditPreview>
  /** The Edit form's lists. Refused as the edit would be. */
  editOptions(requestId: number, signal?: AbortSignal): Promise<EditOptions>
  /** The Reschedule form's calendar (`month` is "YYYY-MM"; both left out: the held appointment's), clinics and reasons. */
  rescheduleOptions(requestId: number, query: { clinicId?: number; month?: string }, signal?: AbortSignal): Promise<RescheduleOptions>
  /** The impact check of a new slot, without saving anything. Refused as the reschedule would be. */
  previewReschedule(requestId: number, payload: ReschedulePayload, signal?: AbortSignal): Promise<ReschedulePreview>
  /** Every level's recipients and deadline, and the SLA and risk impact. Saves nothing; refused as escalating would be. */
  previewEscalation(requestId: number, signal?: AbortSignal): Promise<EscalationPreview>
  /** What cancelling would affect, the dates allowed, and who would approve it. Saves nothing; refused as cancelling would be. */
  previewCancellation(requestId: number, signal?: AbortSignal): Promise<CancellationPreview>
  /** Asks to reopen a cancelled request; `version` is the request's. Once approved, a new draft copy is made. */
  reopen(requestId: number, input: { reasonCode: string | null; reasonText: string | null; version: number }, idempotencyKey: string): Promise<ChangeRequestChange>
  /** The current recipient's commands on an open escalation; `version` is the change request's. */
  acknowledgeEscalation(changeRequestId: number, version: number, idempotencyKey: string): Promise<ChangeRequestChange>
  addEscalationNote(changeRequestId: number, input: { version: number; text: string | null }, idempotencyKey: string): Promise<ChangeRequestChange>
  resolveEscalation(changeRequestId: number, input: { version: number; summary: string | null }, idempotencyKey: string): Promise<ChangeRequestChange>
  /** To the next level, with its people and a new deadline. */
  escalateFurther(changeRequestId: number, input: { version: number; note: string | null }, idempotencyKey: string): Promise<ChangeRequestChange>
  /** Creates a change request, as a draft or submitted at once. An edit of minor fields only is applied at once ('Applied'). */
  create(requestId: number, input: CreateChangeRequest, idempotencyKey: string): Promise<ChangeRequestChange>
  /** Changes the author's draft; `version` is the change request's. */
  updateDraft(changeRequestId: number, input: UpdateChangeRequest): Promise<ChangeRequestChange>
  submit(changeRequestId: number, input: { version: number; requestVersion: number }, idempotencyKey: string): Promise<ChangeRequestChange>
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
  reasons(set: ChangeReasonSet, signal?: AbortSignal): Promise<ChangeReasons>
}

const decide = (instanceId: number, level: number, decision: string, body: unknown, idempotencyKey: string) =>
  requestJson<ChangeRequestChange>(`/approvals/${instanceId}/steps/${level}/${decision}`, {
    base: API_BASE,
    method: 'POST',
    body,
    headers: { 'Idempotency-Key': idempotencyKey },
  })

const escalation = (changeRequestId: number, command: string, body: unknown, idempotencyKey: string) =>
  requestJson<ChangeRequestChange>(`/escalations/${changeRequestId}/${command}`, {
    base: API_BASE,
    method: 'POST',
    body,
    headers: { 'Idempotency-Key': idempotencyKey },
  })

export const apiChangeRequestService: ChangeRequestService = {
  list: (requestId, kind, signal) => requestJson<ChangeRequestList>(`/${requestId}/change-requests`, { query: { kind }, signal }),
  get: (changeRequestId, signal) => requestJson<ChangeRequest>(`/change-requests/${changeRequestId}`, { base: API_BASE, signal }),
  previewEdit: (requestId, payload, signal) =>
    requestJson<EditPreview>(`/medical-requests/${requestId}/edit/preview`, { base: API_BASE, method: 'POST', body: { payload: payload ?? {} }, signal }),
  editOptions: (requestId, signal) => requestJson<EditOptions>(`/medical-requests/${requestId}/edit/options`, { base: API_BASE, signal }),
  rescheduleOptions: (requestId, query, signal) =>
    requestJson<RescheduleOptions>(`/medical-requests/${requestId}/reschedule/options`, { base: API_BASE, query, signal }),
  previewReschedule: (requestId, payload, signal) =>
    requestJson<ReschedulePreview>(`/medical-requests/${requestId}/reschedule/preview`, { base: API_BASE, method: 'POST', body: { payload }, signal }),
  previewEscalation: (requestId, signal) =>
    requestJson<EscalationPreview>(`/medical-requests/${requestId}/escalate/preview`, { base: API_BASE, method: 'POST', signal }),
  previewCancellation: (requestId, signal) =>
    requestJson<CancellationPreview>(`/medical-requests/${requestId}/cancel/preview`, { base: API_BASE, method: 'POST', signal }),
  reopen: (requestId, input, idempotencyKey) =>
    requestJson<ChangeRequestChange>(`/medical-requests/${requestId}/reopen`, {
      base: API_BASE,
      method: 'POST',
      body: input,
      headers: { 'Idempotency-Key': idempotencyKey },
    }),
  acknowledgeEscalation: (id, version, key) => escalation(id, 'acknowledge', { version }, key),
  addEscalationNote: (id, input, key) => escalation(id, 'notes', input, key),
  resolveEscalation: (id, input, key) => escalation(id, 'resolve', input, key),
  escalateFurther: (id, input, key) => escalation(id, 'escalate-further', input, key),
  create: (requestId, input, idempotencyKey) =>
    requestJson<ChangeRequestChange>(`/medical-requests/${requestId}/change-requests`, {
      base: API_BASE,
      method: 'POST',
      body: input,
      headers: { 'Idempotency-Key': idempotencyKey },
    }),
  updateDraft: (changeRequestId, input) =>
    requestJson<ChangeRequestChange>(`/change-requests/${changeRequestId}`, { base: API_BASE, method: 'PATCH', body: input }),
  submit: (changeRequestId, input, idempotencyKey) =>
    requestJson<ChangeRequestChange>(`/change-requests/${changeRequestId}/submit`, {
      base: API_BASE,
      method: 'POST',
      body: input,
      headers: { 'Idempotency-Key': idempotencyKey },
    }),
  withdraw: (changeRequestId, version) =>
    requestJson<ChangeRequestChange>(`/change-requests/${changeRequestId}/withdraw`, { base: API_BASE, method: 'POST', body: { version } }),
  approve: (instanceId, level, input, key) => decide(instanceId, level, 'approve', input, key),
  reject: (instanceId, level, input, key) => decide(instanceId, level, 'reject', input, key),
  acknowledge: (instanceId, level, input, key) => decide(instanceId, level, 'acknowledge', input, key),
  reasons: (set, signal) => requestJson<ChangeReasons>(`/change-reasons/${set}`, { base: API_BASE, signal }),
}
