import type {
  ClinicScheduleInput,
  ClinicScheduleSaved,
  DraftInput,
  DraftSaved,
  DraftView,
  Readiness,
  ReviewSaved,
  ServiceCoverageInput,
  ServiceCoverageMode,
} from '../types/medicalRequest.ts'
import { requestJson, requestNoContent } from './http.ts'

/**
 * The signed-in user's own medical request drafts. Failures reject with ApiProblem: 'validation' (field errors),
 * 'not-found' (missing or another user's draft) and 'conflict' (conflictCode 'stale-version' or 'not-a-draft').
 */
export interface DraftService {
  /** Creates a draft; the server gives it its request number. */
  create(input: DraftInput, signal?: AbortSignal): Promise<DraftSaved>
  /** Replaces every Step 1 field; `version` is the one the draft had when it was loaded or last saved. */
  update(id: number, input: DraftInput, version: number, signal?: AbortSignal): Promise<DraftSaved>
  /** Replaces Step 2 (services, package, coverage), checked in `mode`. */
  updateServiceCoverage(id: number, input: ServiceCoverageInput, mode: ServiceCoverageMode, version: number, signal?: AbortSignal): Promise<DraftSaved>
  /**
   * Replaces Step 3 (clinic, appointment, warnings acknowledged), checked in `mode`. The answer, and a 400's
   * ApiProblem, carry the schedule's warnings.
   */
  updateClinicSchedule(
    id: number,
    input: ClinicScheduleInput,
    mode: ServiceCoverageMode,
    version: number,
    signal?: AbortSignal,
  ): Promise<ClinicScheduleSaved>
  get(id: number, signal?: AbortSignal): Promise<DraftView>
  /**
   * Saves Step 4's remarks (the same field as Step 1's) with the request's `version`. In 'advance' mode every readiness
   * rule must pass first; otherwise nothing is saved and the 400's ApiProblem carries `readiness`.
   */
  updateReview(id: number, remarks: string | null, mode: ServiceCoverageMode, version: number, signal?: AbortSignal): Promise<ReviewSaved>
  /** The saved draft's submission readiness, worked out now. */
  readiness(id: number, signal?: AbortSignal): Promise<Readiness>
  /** Deletes the draft for good, with its files. */
  discard(id: number): Promise<void>
}

export const apiDraftService: DraftService = {
  create: (input, signal) => requestJson<DraftSaved>('/drafts', { method: 'POST', body: input, signal }),
  update: (id, input, version, signal) =>
    requestJson<DraftSaved>(`/drafts/${id}`, { method: 'PUT', body: { ...input, version }, signal }),
  updateServiceCoverage: (id, input, mode, version, signal) =>
    requestJson<DraftSaved>(`/drafts/${id}/service-coverage`, { method: 'PUT', body: { ...input, mode, version }, signal }),
  updateClinicSchedule: (id, input, mode, version, signal) =>
    requestJson<ClinicScheduleSaved>(`/drafts/${id}/clinic-schedule`, { method: 'PUT', body: { ...input, mode, version }, signal }),
  get: (id, signal) => requestJson<DraftView>(`/drafts/${id}`, { signal }),
  updateReview: (id, remarks, mode, version, signal) =>
    requestJson<ReviewSaved>(`/drafts/${id}/review`, { method: 'PUT', body: { remarks, mode, version }, signal }),
  readiness: (id, signal) => requestJson<Readiness>(`/drafts/${id}/readiness`, { signal }),
  discard: (id) => requestNoContent(`/drafts/${id}`, { method: 'DELETE' }),
}
