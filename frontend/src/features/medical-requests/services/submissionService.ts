import type { SubmissionConfirmation, SubmissionResult } from '../types/medicalRequest.ts'
import { requestJson } from './http.ts'

export type SubmitInput = { version: number; attested: boolean; duplicateReason?: string }

/**
 * Step 5 (section 14.12). Failures reject with ApiProblem: 'validation' (code 'attestation-required',
 * 'idempotency-key' or 'not-ready', with `readiness`), 'conflict' (conflictCode 'slot-taken' with `readiness`,
 * 'duplicate-request' with `duplicates`, 'stale-version' or 'not-a-draft'), 'forbidden' and 'not-found'.
 */
export interface SubmissionService {
  /**
   * Submits the draft. `idempotencyKey` is a UUID: sending the same key again (a retry after a network error) answers
   * the first success again instead of submitting twice.
   */
  submit(id: number, input: SubmitInput, idempotencyKey: string, signal?: AbortSignal): Promise<SubmissionResult>
  /** The submitted page's data, for the caller's own request past Draft (404 for a draft). */
  confirmation(id: number, signal?: AbortSignal): Promise<SubmissionConfirmation>
}

export const apiSubmissionService: SubmissionService = {
  submit: (id, input, idempotencyKey, signal) =>
    requestJson<SubmissionResult>(`/drafts/${id}/submit`, {
      method: 'POST',
      body: input,
      headers: { 'Idempotency-Key': idempotencyKey },
      signal,
    }),
  confirmation: (id, signal) => requestJson<SubmissionConfirmation>(`/${id}/confirmation`, { signal }),
}
