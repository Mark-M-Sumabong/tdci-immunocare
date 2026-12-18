import type {
  CancelReason,
  CheckInInput,
  ConfirmScheduleInput,
  ContentDisposition,
  DecisionResult,
  DocumentsTabSections,
  EditableDetails,
  EditDetailsInput,
  EditDetailsResult,
  FinalizeInput,
  FinalizeOptions,
  ProgressInput,
  RejectionReason,
  RequestDocumentType,
  RequestFrame,
  RequestDetailsTab,
  RequestOverview,
  RescheduleInput,
  ReviewDone,
  ResultOptions,
  ResultsCorrectionInput,
  ResultsInput,
  ScheduleOptions,
  StageDocumentUploaded,
  WaiveReason,
} from '../types/requestDetail.ts'
import { UPLOAD_TIMEOUT_MS, requestBlob, requestJson } from './http.ts'

/**
 * The Request Full Details page (medical-request-detail.md, section 3). Failures reject with ApiProblem:
 * 'not-found' for anything the viewer can't open (another user's or client's request, an unknown id), 'forbidden'
 * without medical-requests.view, 'unavailable' otherwise. The API writes the access log (decision 7).
 */
export interface RequestDetailService {
  /** The page frame, or a reference to open the caller's own draft in the wizard. */
  frame(id: number, signal?: AbortSignal): Promise<RequestFrame>
  /** The Overview tab. Call it after the frame, so the frame's access-log entry exists first. */
  overview(id: number, signal?: AbortSignal): Promise<RequestOverview>
  /** The Request Details tab (medical-request-details-tab.md, section 3.1). */
  requestDetails(id: number, signal?: AbortSignal): Promise<RequestDetailsTab>
  /**
   * The Documents tab (medical-request-detail.md, section 14.2): its sections, metadata only. `history` adds the
   * superseded documents. Clinical rows the viewer can't read are left out; the API logs every clinical listing.
   */
  documents(id: number, history: boolean, signal?: AbortSignal): Promise<DocumentsTabSections>
  /** A document included at submission. Every call is audited as a view or a download. */
  documentContent(id: number, attachmentId: number, disposition: ContentDisposition, signal?: AbortSignal): Promise<Blob>
  /**
   * Approves a request waiting for approval (section 9.3). `idempotencyKey` is a UUID: sending it again (a retry
   * after no answer) answers the first result instead of deciding twice. Rejects with ApiProblem: 'validation'
   * (field errors, or code 'idempotency-key'), 'forbidden' (code 'own-request' for the submitter), 'not-found', or
   * 'conflict' (code 'not-pending-approval', 'stale-version' or 'idempotency-key-reused').
   */
  approve(id: number, input: { version: number; note: string | null }, idempotencyKey: string): Promise<DecisionResult>
  /** Rejects a request waiting for approval; answers as `approve` does. The reason is required. */
  reject(id: number, input: { version: number; reason: string }, idempotencyKey: string): Promise<DecisionResult>
  /**
   * The Confirm Schedule and Reschedule dialogs' data (section 10.3): one clinic's month (`YYYY-MM`; the held
   * appointment's month when left out). Rejects with 'validation', 'forbidden', 'not-found' or 'conflict'
   * (code 'not-schedulable').
   */
  scheduleOptions(id: number, query: { clinicId?: number; month?: string }, signal?: AbortSignal): Promise<ScheduleOptions>
  /**
   * Approved → Scheduled. Same key rules as `approve`. Rejects with 'validation' (field errors, or code
   * 'idempotency-key'), 'forbidden', 'not-found', or 'conflict' (code 'not-approved', 'slot-taken', 'stale-version',
   * 'idempotency-key-reused', 'appointment-started' or 'document-not-on-request').
   */
  confirmSchedule(id: number, input: ConfirmScheduleInput, idempotencyKey: string): Promise<DecisionResult>
  /** Moves a confirmed appointment; as `confirmSchedule`, plus 'not-scheduled' and 'reschedule-limit'. */
  reschedule(id: number, input: RescheduleInput, idempotencyKey: string): Promise<DecisionResult>
  /** The upload dialog's document types; 'not-found' when the viewer can't open the request. */
  documentTypes(id: number, signal?: AbortSignal): Promise<RequestDocumentType[]>
  /**
   * Uploads one document at the current stage (S6), checked as in Step 4. Rejects with 'validation' (with the
   * upload's code), 'forbidden', 'not-found', or 'conflict' (code 'documents-closed').
   */
  uploadDocument(id: number, file: File, documentTypeId: number): Promise<StageDocumentUploaded>
  /**
   * Scheduled → InProgress (section 11.3): records the crew member's arrival at the clinic, on or after the
   * appointment day. Same key rules as `approve`. Rejects with 'validation' (field errors on `checkedInAt`, or code
   * 'idempotency-key'), 'forbidden', 'not-found', or 'conflict' (code 'not-scheduled', 'before-appointment',
   * 'stale-version' or 'idempotency-key-reused').
   */
  checkIn(id: number, input: CheckInInput, idempotencyKey: string): Promise<DecisionResult>
  /**
   * Records the procedures' progress (stays InProgress). Nothing changed answers the same version. Rejects with
   * 'validation' (field errors keyed `procedures[i].status`, `procedures[i].completedAt` or `procedures[i].reasonCode`,
   * or code 'idempotency-key'), 'forbidden', 'not-found', or 'conflict' (code 'not-in-examination', 'stale-version',
   * 'idempotency-key-reused' or 'procedure-not-on-request').
   */
  updateProgress(id: number, input: ProgressInput, idempotencyKey: string): Promise<DecisionResult>
  /** The progress dialog's reasons for Waived; 'not-found' when the viewer can't open the request. */
  waiveReasons(id: number, signal?: AbortSignal): Promise<WaiveReason[]>
  /** The Cancel dialog's reasons (medical-request-actions.md, C3); 'not-found' when the viewer can't open the request. */
  cancelReasons(id: number, signal?: AbortSignal): Promise<CancelReason[]>
  /**
   * Pending Approval, Approved or Scheduled → Cancelled (C1–C4). Same key rules as `approve`. Rejects with
   * 'validation' (field errors on `reasonCode` or `note`, or code 'idempotency-key'), 'forbidden', 'not-found', or
   * 'conflict' (code 'wrong-status' or 'request-closed' with the current status, 'stale-version', 'idempotency-key-reused').
   */
  cancel(id: number, input: { version: number; reasonCode: string; note: string | null }, idempotencyKey: string): Promise<DecisionResult>
  /**
   * What the Edit dialog starts from (E3). Refused as the edit is: 'forbidden' for anyone but the creator, 'not-found',
   * or 'conflict' (code 'wrong-status' or 'request-closed' with the current status).
   */
  editableDetails(id: number, signal?: AbortSignal): Promise<EditableDetails>
  /**
   * Edits the five details of a request pending approval (E1–E5). Same key rules as `approve`. Rejects with
   * 'validation' (field errors with the Step 1 keys, or code 'idempotency-key'), 'forbidden', 'not-found', or
   * 'conflict' (code 'wrong-status' or 'request-closed', 'stale-version', 'idempotency-key-reused').
   */
  editDetails(id: number, input: EditDetailsInput, idempotencyKey: string): Promise<EditDetailsResult>
  /**
   * InProgress → ForReview (section 12.3): records each test's result, the medical result and the clearance, and
   * links the final documents. Same key rules as `approve`. Rejects with 'validation' (field errors keyed
   * `procedures[i].resultCode`, `medicalResult`, `clearance`, `restrictionSummary`, `releasedAt`, `validUntil` or
   * `documentIds`, or code 'idempotency-key'), 'forbidden', 'not-found', or 'conflict' (code 'not-in-examination',
   * 'tests-unfinished', 'stale-version', 'idempotency-key-reused', 'procedure-not-on-request' or
   * 'document-not-on-request').
   */
  recordResults(id: number, input: ResultsInput, idempotencyKey: string): Promise<DecisionResult>
  /**
   * Corrects recorded results while in Results & Clearance (R7). As `recordResults`, plus `reasonCode`, with
   * 'not-for-review' instead of 'not-in-examination'. TODO(results-correction-ui): no dialog calls it yet.
   */
  correctResults(id: number, input: ResultsCorrectionInput, idempotencyKey: string): Promise<DecisionResult>
  /** What the Record Results dialog offers; 'forbidden' without record-results, 'not-found' as above. */
  resultOptions(id: number, signal?: AbortSignal): Promise<ResultOptions>
  /**
   * ForReview → Completed (section 13.3): Finalize & Release to Deployment. Same key rules as `approve`. Rejects with
   * 'validation' (field errors keyed `dispositionCode` or `closingNote`, or code 'idempotency-key'), 'forbidden'
   * (without finalize or outcome access), 'not-found', or 'conflict' (code 'request-closed', 'not-for-review',
   * 'results-pending', 'final-documents-missing' with `missing`, 'stale-version' or 'idempotency-key-reused').
   */
  finalize(id: number, input: FinalizeInput, idempotencyKey: string): Promise<DecisionResult>
  /** What the Finalize dialog offers; 'forbidden' without finalize, 'not-found' without outcome access or as above. */
  finalizeOptions(id: number, signal?: AbortSignal): Promise<FinalizeOptions>
  /**
   * Verifies a request-creation document pending review (section 14.3). `version` is the document's; the note is
   * optional (≤ 500). Same key rules as `approve`. Rejects with 'validation' (field errors on `version` or `note`, or
   * code 'idempotency-key'), 'forbidden' (code 'own-upload' for the uploader), 'not-found', or 'conflict' (code
   * 'not-pending-review', 'superseded', 'stale-version', 'review-closed', 'request-closed' or 'idempotency-key-reused').
   */
  verifyDocument(id: number, attachmentId: number, input: { version: number; note: string | null }, idempotencyKey: string): Promise<ReviewDone>
  /** Rejects a document pending review, with a reason code (text required for one that asks for it); as `verifyDocument`. */
  rejectDocument(
    id: number,
    attachmentId: number,
    input: { version: number; reasonCode: string; text: string | null },
    idempotencyKey: string,
  ): Promise<ReviewDone>
  /**
   * Replaces a document pending review or rejected with a new file (Step 4's file rules); answers the new document.
   * As `verifyDocument`, plus 'validation' with the upload's code and 'conflict' code 'not-replaceable'.
   */
  replaceDocument(id: number, attachmentId: number, file: File, version: number, idempotencyKey: string): Promise<ReviewDone>
  /** Decides whether a Conditional requirement applies, with a reason (required, ≤ 500); as `verifyDocument`, plus 'not-conditional'. */
  setRequirementApplicability(
    id: number,
    requirementId: number,
    input: { version: number; applies: boolean; reason: string },
    idempotencyKey: string,
  ): Promise<ReviewDone>
  /**
   * Uploads a document for a type in the request's requirements, while documents are under review. No key. Rejects
   * with 'validation' (code 'not-requirement' on `documentTypeId`, or the upload's code), 'forbidden', 'not-found', or
   * 'conflict' ('review-closed' or 'request-closed').
   */
  uploadRequirementDocument(id: number, file: File, documentTypeId: number): Promise<ReviewDone>
  /** The client's active rejection reasons; 'forbidden' without verify-documents. */
  rejectionReasons(signal?: AbortSignal): Promise<RejectionReason[]>
}

export const apiRequestDetailService: RequestDetailService = {
  frame: (id, signal) => requestJson<RequestFrame>(`/${id}`, { signal }),
  overview: (id, signal) => requestJson<RequestOverview>(`/${id}/overview`, { signal }),
  requestDetails: (id, signal) => requestJson<RequestDetailsTab>(`/${id}/request-details`, { signal }),
  documents: (id, history, signal) =>
    requestJson<DocumentsTabSections>(`/${id}/documents`, { query: history ? { history: 'true' } : undefined, signal }),
  documentContent: (id, attachmentId, disposition, signal) =>
    requestBlob(`/${id}/documents/${attachmentId}/content`, { query: { disposition }, signal, timeoutMs: UPLOAD_TIMEOUT_MS }),
  approve: (id, input, idempotencyKey) =>
    requestJson<DecisionResult>(`/${id}/approve`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  reject: (id, input, idempotencyKey) =>
    requestJson<DecisionResult>(`/${id}/reject`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  scheduleOptions: (id, query, signal) => requestJson<ScheduleOptions>(`/${id}/schedule-options`, { query, signal }),
  confirmSchedule: (id, input, idempotencyKey) =>
    requestJson<DecisionResult>(`/${id}/confirm-schedule`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  reschedule: (id, input, idempotencyKey) =>
    requestJson<DecisionResult>(`/${id}/reschedule`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  documentTypes: (id, signal) => requestJson<RequestDocumentType[]>(`/${id}/document-types`, { signal }),
  uploadDocument: (id, file, documentTypeId) => {
    const form = new FormData()
    form.append('file', file, file.name)
    form.append('documentTypeId', String(documentTypeId))
    return requestJson<StageDocumentUploaded>(`/${id}/documents`, { method: 'POST', body: form, timeoutMs: UPLOAD_TIMEOUT_MS })
  },
  checkIn: (id, input, idempotencyKey) =>
    requestJson<DecisionResult>(`/${id}/check-in`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  updateProgress: (id, input, idempotencyKey) =>
    requestJson<DecisionResult>(`/${id}/progress`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  waiveReasons: (id, signal) => requestJson<WaiveReason[]>(`/${id}/waive-reasons`, { signal }),
  cancelReasons: (id, signal) => requestJson<CancelReason[]>(`/${id}/cancel-reasons`, { signal }),
  cancel: (id, input, idempotencyKey) =>
    requestJson<DecisionResult>(`/${id}/cancel`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  editableDetails: (id, signal) => requestJson<EditableDetails>(`/${id}/details`, { signal }),
  editDetails: (id, input, idempotencyKey) =>
    requestJson<EditDetailsResult>(`/${id}/details`, { method: 'PUT', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  recordResults: (id, input, idempotencyKey) =>
    requestJson<DecisionResult>(`/${id}/results`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  correctResults: (id, input, idempotencyKey) =>
    requestJson<DecisionResult>(`/${id}/results/corrections`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  resultOptions: (id, signal) => requestJson<ResultOptions>(`/${id}/result-options`, { signal }),
  finalize: (id, input, idempotencyKey) =>
    requestJson<DecisionResult>(`/${id}/finalize`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  finalizeOptions: (id, signal) => requestJson<FinalizeOptions>(`/${id}/finalize-options`, { signal }),
  verifyDocument: (id, attachmentId, input, idempotencyKey) =>
    requestJson<ReviewDone>(`/${id}/documents/${attachmentId}/verify`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  rejectDocument: (id, attachmentId, input, idempotencyKey) =>
    requestJson<ReviewDone>(`/${id}/documents/${attachmentId}/reject`, { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
  replaceDocument: (id, attachmentId, file, version, idempotencyKey) => {
    const form = new FormData()
    form.append('file', file, file.name)
    form.append('version', String(version))
    return requestJson<ReviewDone>(`/${id}/documents/${attachmentId}/replace`, {
      method: 'POST',
      body: form,
      headers: { 'Idempotency-Key': idempotencyKey },
      timeoutMs: UPLOAD_TIMEOUT_MS,
    })
  },
  setRequirementApplicability: (id, requirementId, input, idempotencyKey) =>
    requestJson<ReviewDone>(`/${id}/requirements/${requirementId}/applicability`, {
      method: 'POST',
      body: input,
      headers: { 'Idempotency-Key': idempotencyKey },
    }),
  uploadRequirementDocument: (id, file, documentTypeId) => {
    const form = new FormData()
    form.append('file', file, file.name)
    form.append('documentTypeId', String(documentTypeId))
    return requestJson<ReviewDone>(`/${id}/requirements/documents`, { method: 'POST', body: form, timeoutMs: UPLOAD_TIMEOUT_MS })
  },
  rejectionReasons: (signal) => requestJson<RejectionReason[]>('/rejection-reasons', { signal }),
}
