import type { ChangeRequestKind } from '../detail/actions/types.ts'
import type {
  ContentDisposition,
  CoverageType,
  IsoDate,
  MedicalRequestKind,
  MedicalRequestPriority,
  MedicalRequestStatus,
  MilestoneKey,
} from './medicalRequest.ts'

// The Request Full Details page's API (docs/architecture/medical-request-detail.md, section 3).

/** The detail page's tabs, in their order. `visibleTabs` says which of them the viewer gets (decision 9). */
export const REQUEST_TABS = [
  'overview',
  'request-details',
  'documents',
  'process-tracking',
  'sla',
  'cost-coverage',
  'notes',
  'audit-trail',
] as const

export type RequestTabId = (typeof REQUEST_TABS)[number]

export function isRequestTab(value: string): value is RequestTabId {
  return (REQUEST_TABS as readonly string[]).includes(value)
}

export type RequestAction =
  | 'edit'
  | 'approve'
  | 'reject'
  | 'confirm-schedule'
  | 'check-in'
  | 'reschedule'
  | 'update-progress'
  | 'record-results'
  | 'correct-results'
  | 'finalize'
  | 'upload-document'
  | 'escalate'
  | 'cancel'
  | 'reopen'

/** The header's order (section 9.2, A4; S12; M13; R10; F11). */
export const REQUEST_ACTION_ORDER: readonly RequestAction[] = [
  'edit',
  'approve',
  'reject',
  'confirm-schedule',
  'check-in',
  'reschedule',
  'update-progress',
  'record-results',
  'correct-results',
  'finalize',
  'upload-document',
  'escalate',
  'cancel',
  'reopen',
]

/** The Clinic Scheduled stage's actions, each with its dialog (section 10). */
export type ScheduleAction = 'confirm-schedule' | 'upload-document'

/** The Medical Examination stage's actions, each with its dialog (section 11). */
export type ExaminationAction = 'check-in' | 'update-progress'

/** Approve or Reject: the decisions on a request waiting for approval (section 9.3). */
export type RequestDecision = 'approve' | 'reject'

export type SlaStatus = 'NotStarted' | 'OnTrack' | 'AtRisk' | 'Breached' | 'Met' | 'NotApplicable'

export type DetailMilestoneState = 'completed' | 'current' | 'upcoming' | 'stopped'

export type CrewSummary = {
  id: number
  displayName: string
  employeeNumber: string
  initials: string
  position: string
  vesselName: string | null
  employment: 'Active' | 'Inactive'
}

export type TargetCompletion = { date: IsoDate; workingDays: number }

export type SlaSummary = {
  status: SlaStatus
  targetWorkingDays: number
  /** Always 'approval' (decision 2). */
  startsAt: 'approval'
  startedAt: string | null
  /** The SLA's last working day; it ends at the end of that day in the client's time zone. */
  dueDate: IsoDate | null
  /** While the clock runs on an open request; null otherwise. */
  remaining: { days: number; overdue: boolean } | null
  /** Only once the recorded results stopped the clock (R6): then the status is Met or Breached. */
  stoppedAt?: string
  /** Only once stopped: the final turnaround in working days. */
  elapsedDays?: number
}

export type DetailMilestone = {
  key: MilestoneKey
  state: DetailMilestoneState
  actualAt: string | null
  /** An expected date for a milestone not reached yet; never shown as done. */
  expectedOn: IsoDate | null
}

/** GET /{id} for a submitted request (section 3.1). */
export type RequestDetail = {
  id: number
  status: Exclude<MedicalRequestStatus, 'Draft'>
  requestNumber: string
  draftNumber: string
  crew: CrewSummary
  servicePurpose: { purpose: string; services: string[] }
  deployment: { vesselName: string; joiningDate: IsoDate } | null
  requestedAt: string | null
  targetCompletion: TargetCompletion
  sla: SlaSummary
  milestones: DetailMilestone[]
  allowedActions: RequestAction[]
  visibleTabs: RequestTabId[]
  /** The concurrency token the Approve and Reject dialogs send (frame change F1). */
  version: number
  /** Only once results are recorded, and only with view-clearance or clinical access (R3). */
  outcome?: ResultsOutcome
  /** Completed, Rejected or Cancelled: read-only, no actions (F2). Absent otherwise. */
  closed?: true
  /** Completed through Finalize & Release (F10); older Completed requests don't have it. Absent otherwise. */
  finalized?: true
  /** An Edit, Reschedule, Cancellation or Reopen waiting for approval, to link to its page. Absent otherwise. */
  pendingChange?: ChangeRequestKind
  /** The level of its open escalation. Absent when none is open. */
  escalationLevel?: number
  /** The cancelled request this one was copied from, and the copy a cancelled one was reopened as. Absent otherwise. */
  reopenedFrom?: RequestLink
  reopenedAs?: RequestLink
  /** The viewer can read it and do nothing else (T-3). Absent otherwise. */
  readOnly?: true
}

export type RequestLink = { id: number; number: string; canOpen: boolean }

// ---- Results & Clearance (section 12) ----

/** The overall medical result (R4). */
export const MEDICAL_RESULTS = ['FitToWork', 'FitWithRestrictions', 'Unfit', 'PendingFurtherEvaluation'] as const

export type MedicalResult = (typeof MEDICAL_RESULTS)[number]

/** The medical clearance (R4); which ones go with each result comes from the result options. */
export const MEDICAL_CLEARANCES = ['Cleared', 'ConditionallyCleared', 'NotCleared', 'Pending'] as const

export type MedicalClearance = (typeof MEDICAL_CLEARANCES)[number]

/** A test's result status (R4): chosen by the recorder, suggested by the result code. */
export type ResultStatus = 'Cleared' | 'Flagged'

/** The frame's outcome, for the header chip and the tracker (R3, R9). */
export type ResultsOutcome = { medicalResult: MedicalResult; clearance: MedicalClearance }

/** Valid Until is required for these clearances and refused for the others (R5). */
export function clearanceHasValidity(clearance: MedicalClearance): boolean {
  return clearance === 'Cleared' || clearance === 'ConditionallyCleared'
}

/** GET /{id} for the caller's own draft: open it in the wizard instead. */
export type DraftReference = { id: number; status: 'Draft'; draftNumber: string }

export type RequestFrame = RequestDetail | DraftReference

export function isDraftReference(frame: RequestFrame): frame is DraftReference {
  return frame.status === 'Draft'
}

export type CalloutKey =
  | 'pending-approval'
  | 'approved'
  | 'scheduled'
  | 'in-examination'
  | 'results-review'
  | 'completed'
  | 'rejected'
  | 'cancelled'

export type ChecklistKey = 'information-captured' | 'priority-and-target-set' | 'documents-listed' | 'submitted-to-approval'

export type OverviewTimelineState = 'completed' | 'next' | 'after-approval' | 'pending' | 'stopped'

export type NextActionKey =
  | 'approval-required'
  | 'awaiting-clinic-scheduling'
  | 'examination-scheduled'
  | 'proceed-to-examination'
  | 'awaiting-results'
  | 'examination-in-progress'
  | 'awaiting-clinician-evaluation'
  | 'clearance-review'
  | 'proceed-to-fit-to-work'
  | 'review-restrictions'
  | 'not-cleared'
  | 'further-evaluation-required'
  | 'results-released'
  | 'onboarding-deployment'
  | 'onboarding-with-restrictions'
  | 'replacement-required'
  | 'clearance-expired'
  | 'request-completed'
  | 'none'
  | 'request-rejected'
  | 'request-cancelled'

export type InitialDocument = {
  id: number
  fileName: string
  documentType: string
  contentType: string
  sizeBytes: number
}

// ---- The Overview's sections (section 9.4): today's six cards keep the data of section 3.2. ----

export type CreationDetails = {
  requestNumber: string
  requestedAt: string | null
  requestedBy: string
  requestType: { kind: MedicalRequestKind; otherText: string | null }
  purpose: string
  vesselName: string | null
  priority: MedicalRequestPriority
  coverage: { type: CoverageType; companySharePercent: number | null } | null
}

export type InitiationSummary = {
  callout: { key: CalloutKey; params: { purpose: string; approverRoles: string[] } }
  checklist: { key: ChecklistKey; done: boolean }[]
}

export type OverviewTimelineItem = {
  key: MilestoneKey
  state: OverviewTimelineState
  at: string | null
  expectedOn: IsoDate | null
  by: string | null
}

export type InformationAtCreation = {
  purpose: string
  targetCompletion: TargetCompletion
  slaTargetWorkingDays: number
  slaStartsAt: 'approval'
  slaStatus: SlaStatus
  estimatedCompletion: IsoDate | null
}

export type NextAction = {
  key: NextActionKey
  params: {
    approverRoles: string[] | null
    appointmentDate: IsoDate | null
    clinicName: string | null
    /** proceed-to-examination only. */
    purpose?: string
    /** proceed-to-examination only: HH:mm on the clinic's clock. */
    startTime?: string
    /** examination-in-progress only: procedures finished (M8). */
    done?: number
    /** examination-in-progress only: procedures to do, the evaluation not counted. */
    total?: number
    /** The final keys (F11): who receives the crew member, e.g. "Planning & Deployment". */
    receivingTeam?: string
    /** clearance-expired (and the onboarding keys): the clearance's last valid day. */
    validUntil?: IsoDate
  }
  yourTurn: boolean
}

export type ApprovalDetails = {
  approvedAt: string | null
  /** Null when that user no longer exists. */
  approvedBy: string | null
  /** The approver's own roles that can approve, Administrator included (A6). */
  approverRoles: string[]
  note: string | null
}

export type RequestedSchedule = {
  clinic: { name: string; address: string | null; city: string | null } | null
  date: IsoDate | null
  /** The slot's start on the clinic's clock, HH:mm. */
  startTime: string | null
  timeZoneId: string | null
  packageName: string | null
  /** 'requested' until the clinic confirms (the Clinic Scheduled task). */
  status: 'requested'
}

export type SlaTurnaround = {
  status: SlaStatus
  targetWorkingDays: number
  /** Working days since the SLA started (A5); null before approval. */
  elapsedDays: number | null
  remaining: { days: number; overdue: boolean } | null
  startedAt: string | null
  dueDate: IsoDate | null
  /** Only once the recorded results stopped the clock (R6); `elapsedDays` is then the final turnaround. */
  stoppedAt?: string
  /** Only in the final layout (F7): the final turnaround, one decimal. */
  actualDays?: number
  /** Only in the final layout: actual − target in working days; negative is faster. */
  varianceDays?: number
  /** Only in the final layout: |variance| / target × 100, a whole percent. */
  variancePercent?: number
}

/** The workflow stage a document belongs to (A3, S6, M5, R12). */
export type DocumentStage = 'request-creation' | 'clinic-scheduling' | 'medical-examination' | 'results-clearance'

/** A document the viewer can open. `final` when it is linked to the recorded results (R12) or uploaded at results-clearance (F4). */
export type ReadableStageDocument = InitialDocument & { stage: DocumentStage; uploadedAt: string; restricted?: false; final?: true }

/**
 * A clinical or clearance document the viewer can't read (M6, R3): only its type, stage and upload time. The server
 * leaves out the id, file name, type of content and size (and whether it is final), so there is nothing to open.
 */
export type RestrictedStageDocument = { documentType: string; stage: DocumentStage; uploadedAt: string; restricted: true }

export type StageDocument = ReadableStageDocument | RestrictedStageDocument

export function isRestrictedDocument(document: StageDocument): document is RestrictedStageDocument {
  return document.restricted === true
}

/** The clinic's confirmed appointment (section 10.4). */
export type ClinicScheduleDetails = {
  clinic: { id: number | null; name: string; address: string | null; city: string | null; phone: string | null; email: string | null } | null
  appointmentDate: IsoDate | null
  /** HH:mm on the clinic's clock. */
  appointmentStartTime: string | null
  timeZoneId: string | null
  purpose: string
  coverage: { type: CoverageType; companySharePercent: number | null } | null
  referenceNumber: string | null
  confirmedAt: string | null
  /** Null when that user no longer exists. */
  confirmedBy: string | null
  rescheduleCount: number
  /** Only once checked in (M3). */
  checkedInAt?: string
  /** Who recorded the check-in; only once checked in. */
  checkedInBy?: string
}

export type ProcedureKind = 'Examination' | 'Laboratory' | 'Imaging' | 'Diagnostic' | 'DrugTest' | 'Evaluation'

/** A procedure of the request (S4, M4): never a result. */
export type ScheduledProcedure = {
  id: number
  name: string
  kind: ProcedureKind
  conditional: boolean
  status: ProcedureStatus
  /** Only for Completed. */
  completedAt?: string
  /** Only for Waived: the reason's name. */
  waiveReason?: string
}

/** A procedure's status (S4, M4). */
export type ProcedureStatus = 'Pending' | 'Scheduled' | 'InProgress' | 'Completed' | 'Waived' | 'NotRequired'

/** The statuses Update Progress can set (M4); Pending is the evaluation's until results are recorded. */
export const SETTABLE_PROCEDURE_STATUSES = ['Scheduled', 'InProgress', 'Completed', 'Waived', 'NotRequired'] as const

export type SettableProcedureStatus = (typeof SETTABLE_PROCEDURE_STATUSES)[number]

/** Completed, Waived or Not Required: nothing left to do for it at the clinic (M8). */
export function isFinishedProcedure(status: ProcedureStatus): boolean {
  return status === 'Completed' || status === 'Waived' || status === 'NotRequired'
}

/** The examination's progress (M4, section 11.3): every procedure, and how many of the tests are finished. */
export type ExaminationProgress = { procedures: ScheduledProcedure[]; done: number; total: number }

/** Who cancelled the request, when, from which status and why (medical-request-actions.md, C6). */
export type CancellationDetails = {
  cancelledAt: string
  /** Null when that user no longer exists. */
  cancelledBy: string | null
  fromStatus: MedicalRequestStatus | null
  reasonCode: string
  reason: string
  note: string | null
}

/** A reason the Cancel dialog offers (C3); `other` needs a note. */
export type CancelReason = { code: string; name: string; requiresNote: boolean }

export type RejectionDetails = {
  rejectedAt: string | null
  /** Null when that user no longer exists. */
  rejectedBy: string | null
  reason: string | null
}

/**
 * The Results & Clearance Details card (section 12.3). Clinic, exam date and release time for every viewer. The
 * outcome, Valid Until and the certificate only with view-clearance or clinical access (else `outcomeRestricted`);
 * the restriction summary only with clinical access (else `restrictionsApply` for Fit with Restrictions).
 */
export type ResultsClearanceDetails = {
  clinic: { id: number | null; name: string; address: string | null; city: string | null; phone: string | null; email: string | null } | null
  examDate: IsoDate | null
  releasedAt: string
  medicalResult?: MedicalResult
  clearance?: MedicalClearance
  validUntil?: IsoDate
  /** Whole months from the release date to Valid Until, for "(1 year)"; absent when not whole. */
  validityMonths?: number
  /** The linked clearance certificate, for Download Clearance. */
  certificateDocumentId?: number
  restrictionSummary?: string
  restrictionsApply?: true
  outcomeRestricted?: true
}

/** One test's coded result (R4): never a value. `resultCode` and the rest only for Completed tests. */
export type ExaminationResult = {
  id: number
  name: string
  kind: ProcedureKind
  status: ProcedureStatus
  resultCode?: string
  /** The code's name; absent for the evaluation, whose code is the medical result. */
  resultName?: string
  resultStatus?: ResultStatus
}

/** The Medical Examination Results card: the tests only with clinical access (R3); otherwise only `restricted`. */
export type ExaminationResults = { procedures: ExaminationResult[]; restricted?: false } | { restricted: true; procedures?: undefined }

export function isRestrictedResults(results: ExaminationResults): results is { restricted: true } {
  return results.restricted === true
}

// ---- Fit-to-Work / Final (section 13) ----

/** The final status (F1): Completed – Cleared, Completed – Cleared with Restrictions, Closed – Not Cleared. */
export type FinalStatus = 'cleared' | 'cleared-with-restrictions' | 'not-cleared'

/** Readiness as shown (F5): Expired once Valid Until has passed, on the client's clock. */
export type ClearanceReadiness = 'ready-for-onboarding' | 'ready-with-restrictions' | 'not-ready' | 'expired'

/**
 * The Final Details card (section 13.3). When, by whom and to which team for every viewer; the outcome, readiness,
 * Valid Until and the certificate only with view-clearance or clinical access (else `outcomeRestricted`). Never the
 * restriction summary.
 */
export type FinalDetails = {
  finalizedAt: string
  /** Null when that user no longer exists. */
  finalizedBy: string | null
  receivingTeam: string
  closingNote?: string
  finalStatus?: FinalStatus
  clearanceType?: string
  clearedOn?: string
  validUntil?: IsoDate
  validityMonths?: number
  readiness?: ClearanceReadiness
  certificateDocumentId?: number
  /** Not Cleared only, and only with outcome access: the disposition reason's name. */
  disposition?: string
  outcomeRestricted?: true
}

/** Each section type with its data. The server's OverviewSectionTypes has the same names. */
export type OverviewSection =
  | { type: 'creationDetails'; data: CreationDetails }
  | { type: 'initiationSummary'; data: InitiationSummary }
  | { type: 'requestTimeline'; data: { items: OverviewTimelineItem[] } }
  | { type: 'informationAtCreation'; data: InformationAtCreation }
  | { type: 'initialDocuments'; data: { documents: InitialDocument[] } }
  | { type: 'nextAction'; data: NextAction }
  | { type: 'approvalDetails'; data: ApprovalDetails }
  | { type: 'requestedSchedule'; data: RequestedSchedule }
  | { type: 'slaTurnaround'; data: SlaTurnaround }
  | { type: 'stageDocuments'; data: { documents: StageDocument[] } }
  | { type: 'rejectionDetails'; data: RejectionDetails }
  | { type: 'cancellationDetails'; data: CancellationDetails }
  | { type: 'clinicScheduleDetails'; data: ClinicScheduleDetails }
  | { type: 'scheduledProcedures'; data: { procedures: ScheduledProcedure[] } }
  | { type: 'examinationProgress'; data: ExaminationProgress }
  | { type: 'resultsClearanceDetails'; data: ResultsClearanceDetails }
  | { type: 'examinationResults'; data: ExaminationResults }
  | { type: 'finalDetails'; data: FinalDetails }
  | { type: 'examinationSummary'; data: ExaminationResults }
  | { type: 'finalDocuments'; data: { documents: StageDocument[] } }

export type OverviewSectionType = OverviewSection['type']

export type OverviewLayout = 'PendingApproval' | 'Approved' | 'Rejected' | 'Scheduled' | 'InProgress' | 'ResultsClearance' | 'FitToWorkFinal'

/** GET /{id}/overview (section 9.2, A2): the status's layout and its sections, in order. */
export type RequestOverview = { layout: OverviewLayout; sections: OverviewSection[] }

/** POST /{id}/approve and /reject: 200 (section 9.3); also confirm-schedule (section 10.3). */
export type DecisionResult = { id: number; status: MedicalRequestStatus; version: number }

/** The problem codes of the decision endpoints (section 9.3). */
export type DecisionProblemCode =
  | 'idempotency-key'
  | 'own-request'
  | 'not-pending-approval'
  | 'stale-version'
  | 'idempotency-key-reused'
  | 'request-closed'
  | 'documents-not-verified'
  | 'clarification-open'


// ---- The Clinic Scheduled stage (section 10.3) ----

/** POST /{id}/confirm-schedule. Leave the date and time out to confirm the requested slot. */
export type ConfirmScheduleInput = {
  version: number
  appointmentDate: IsoDate | null
  appointmentStartTime: string | null
  referenceNumber: string
  documentId: number | null
}

export type ScheduleDayStatus = 'available' | 'full' | 'closed' | 'past' | 'unavailable'

/** GET /{id}/schedule-options: one month of one clinic. The Reschedule page gets it from reschedule/options. */
export type ScheduleOptions = {
  requestId: number
  action: 'confirm-schedule' | 'reschedule'
  current: { clinicId: number; appointmentDate: IsoDate; appointmentStartTime: string; timeZoneId: string } | null
  clinic: { id: number; name: string; city: string; timeZoneId: string }
  month: string
  days: { date: IsoDate; status: ScheduleDayStatus; slots: { startTime: string; status: 'available' | 'full' | 'past' }[] }[]
  clinics: { id: number; name: string; city: string }[]
  reasons: { code: string; name: string }[]
  targetCompletionDate: IsoDate
  turnaroundWorkingDays: number | null
  joiningDate: IsoDate | null
  minDaysBeforeJoining: number
  rescheduleCount: number
  maxReschedules: number
}

/** `clinical` only when true (M6): such a document can't be read back without view-clinical-documents. */
export type RequestDocumentType = { id: number; code: string; name: string; clinical?: true }

/** POST /{id}/documents: 200. Never a storage key or a URL. */
export type StageDocumentUploaded = {
  id: number
  fileName: string
  documentType: string
  contentType: string
  sizeBytes: number
  stage: DocumentStage
  uploadedAt: string
}


// ---- The Medical Examination stage (section 11.3) ----

/** POST /{id}/check-in. Leave `checkedInAt` out for now; otherwise not in the future nor before the appointment day. */
export type CheckInInput = { version: number; checkedInAt: string | null }

/** One procedure's new status. `completedAt` only for Completed (now when left out); `reasonCode` only for Waived. */
export type ProcedureProgressInput = {
  id: number
  status: SettableProcedureStatus
  completedAt: string | null
  reasonCode: string | null
}

/** POST /{id}/progress. Only the procedures sent change, and only if something changed. */
export type ProgressInput = { version: number; procedures: ProcedureProgressInput[] }

/** GET /{id}/waive-reasons: the client's active reasons, in display order. */
export type WaiveReason = { code: string; name: string }

/** The problem codes of check-in and progress (section 11.7). */
export type ExaminationProblemCode =
  | 'idempotency-key'
  | 'not-scheduled'
  | 'before-appointment'
  | 'not-in-examination'
  | 'stale-version'
  | 'idempotency-key-reused'
  | 'procedure-not-on-request'
  | 'request-closed'


// ---- The Results & Clearance stage (section 12.3) ----

/** One Completed test's result. The evaluation and Waived or Not Required tests are left out. */
export type ProcedureResultInput = { id: number; resultCode: string; resultStatus: ResultStatus }

/**
 * POST /{id}/results. `restrictionSummary` only for Fit with Restrictions; `validUntil` only for Cleared and
 * Conditionally Cleared. `documentIds`: at least one Medical Examination Report, plus the certificate when cleared (R12).
 */
export type ResultsInput = {
  version: number
  procedures: ProcedureResultInput[]
  medicalResult: MedicalResult
  clearance: MedicalClearance
  restrictionSummary: string | null
  releasedAt: string
  validUntil: IsoDate | null
  documentIds: number[]
}

/** POST /{id}/results/corrections (R7): only what changes, with a reason. */
export type ResultsCorrectionInput = { version: number; reasonCode: string } & Partial<Omit<ResultsInput, 'version'>>

/** A result code the dialog offers for a test (R4). */
export type ResultCodeOption = { code: string; name: string; suggestedStatus: ResultStatus }

/** GET /{id}/result-options: what the Record Results dialog offers. */
export type ResultOptions = {
  /** Every procedure; `codes` is empty for those that take no result (the evaluation, Waived, Not Required). */
  procedures: { id: number; name: string; kind: ProcedureKind; status: ProcedureStatus; codes: ResultCodeOption[] }[]
  /** The validity rule for the request's purpose (R5). */
  validity: { defaultMonths: number; maxMonths: number }
  /** The clearances allowed with each medical result (R4). */
  clearances: Partial<Record<MedicalResult, MedicalClearance[]>>
  restrictionSummaryMaxLength: number
}

/** GET /{id}/results/correction-options (R7): what Correct Results starts from. Clinical data; each read is logged. */
export type CorrectionOptions = {
  /** The version the recorded values belong to; the correction sends it. */
  version: number
  checkedInAt: string | null
  timeZoneId: string | null
  reasons: { code: string; name: string }[]
  recorded: {
    /** The tests with a result, without the evaluation. `resultName` also for a code deactivated since. */
    procedures: { id: number; resultCode: string; resultName: string; resultStatus: ResultStatus }[]
    medicalResult: MedicalResult
    clearance: MedicalClearance
    restrictionSummary: string | null
    releasedAt: string
    validUntil: IsoDate | null
    documentIds: number[]
  }
  options: ResultOptions
}

/** The problem codes of the results endpoints (section 12.7). */
export type ResultsProblemCode =
  | 'idempotency-key'
  | 'not-in-examination'
  | 'not-for-review'
  | 'tests-unfinished'
  | 'stale-version'
  | 'idempotency-key-reused'
  | 'procedure-not-on-request'
  | 'document-not-on-request'
  | 'request-closed'


// ---- Fit-to-Work / Final (section 13.3) ----

/** Every endpoint that changes a request answers a closed one with 409 and this code, with `status` (F2). */
export const REQUEST_CLOSED = 'request-closed'

/** POST /{id}/finalize. `dispositionCode` is required for Not Cleared and refused otherwise. */
export type FinalizeInput = { version: number; closingNote: string | null; dispositionCode: string | null }

/** A required final document (F4): met by the latest final document of the type. */
export type FinalRequirement = { documentType: { code: string; name: string }; met: boolean; documentId?: number }

/** GET /{id}/finalize-options: what the Finalize & Release dialog shows. */
export type FinalizeOptions = {
  requirements: FinalRequirement[]
  dispositionReasons: { code: string; name: string }[]
  receivingTeam: string
  /** The outcome is Not Cleared. */
  dispositionRequired: boolean
  closingNoteMaxLength: number
}

/** The problem codes of the finalize endpoint (section 13.7). `final-documents-missing` comes with `missing`. */
export type FinalizeProblemCode =
  | 'idempotency-key'
  | 'request-closed'
  | 'not-for-review'
  | 'results-pending'
  | 'final-documents-missing'
  | 'stale-version'
  | 'idempotency-key-reused'

export type { ContentDisposition }

// ---- The Request Details tab (docs/architecture/medical-request-details-tab.md, section 3.1) ----

export type DeploymentStatus = 'Planned' | 'Onboard' | 'Completed' | 'Cancelled'

/** A required component: its name and whether it is done only when required (Q5). Never a status. */
export type RequestComponent = { name: string; conditional: boolean }

/** Where the components come from (Q5): the package before the clinic confirms, its procedures after. */
export type ComponentsSource = 'package' | 'procedures' | 'none'

export type SchedulingCalloutKey = 'awaiting-confirmation' | 'confirmed' | 'closed'

/** A document attached at submission; a clinical one the viewer can't read keeps only its type and time (M6). */
export type SubmittedDocument =
  | { id: number; fileName: string; documentType: string; contentType: string; uploadedBy: string | null; uploadedAt: string; restricted?: false }
  | { documentType: string; uploadedBy: null; uploadedAt: string; restricted: true }

export type RequestDetailsTab = {
  profile: {
    requestNumber: string
    requestType: { kind: MedicalRequestKind; otherText: string | null }
    services: string[]
    purpose: string
    status: MedicalRequestStatus
    requestedAt: string | null
    requestedBy: string
    priority: MedicalRequestPriority
    targetCompletion: TargetCompletion
    slaStatus: SlaStatus
  }
  crew: {
    displayName: string
    employeeNumber: string
    position: string
    company: string
    employment: 'Active' | 'Inactive'
    deployment: { vesselName: string; joiningDate: IsoDate; status: DeploymentStatus | null } | null
  }
  requirement: { examinationType: string; services: string[]; components: RequestComponent[]; componentsSource: ComponentsSource }
  scheduling: {
    clinic: { name: string; address: string | null; city: string | null } | null
    date: IsoDate | null
    /** HH:mm on the clinic's clock. */
    startTime: string | null
    timeZoneId: string | null
    remarks: string | null
    callout: { key: SchedulingCalloutKey; referenceNumber?: string | null; confirmedAt?: string }
  }
  documents: SubmittedDocument[]
  submission: { submittedBy: string | null; submittedAt: string | null; totalDocuments: number }
  timeline: OverviewTimelineItem[]
  nextAction: NextAction
}

// ---- Document verification on the Documents tab (medical-request-detail.md, section 14) ----

export type RequirementLevel = 'Required' | 'Optional' | 'Conditional'
export type RequirementApplicability = 'Applies' | 'DoesNotApply' | 'ToBeConfirmed'
export type DocumentVerificationStatus = 'PendingReview' | 'Verified' | 'Rejected'
/** The uploads table's badge (D2): one label per document, no combinations. */
export type DocumentBadge = 'pending-review' | 'verified' | 'rejected' | 'superseded' | 'uploaded'
export type DocumentRowAction = 'view' | 'download' | 'verify' | 'reject' | 'replace'
export type RequirementAction = 'set-applicability' | 'upload'
export type MissingPendingKind = 'Missing' | 'ToBeConfirmed' | 'PendingReview' | 'Rejected'
/** What resolves a missing or pending row, when the viewer may do it. */
export type ResolveAction = 'upload' | 'set-applicability' | 'review' | 'replace'

/** A text key and its parameters, built on the server (remarks, compliance notes). */
export type TextKey = { key: string; params?: Record<string, string | number> | null }

export type DocumentRequirement = {
  id: number
  documentTypeId: number
  documentType: string
  level: RequirementLevel
  applicability: RequirementApplicability
  /** The condition's text key, on Conditional requirements. */
  conditionNote?: string
  /** A reviewer's decision that a Conditional requirement applies or not. */
  override?: { applies: boolean; reason: string; by: string | null; at: string | null }
  met: boolean
  /** Sent back on Set applicability. */
  version: number
  allowedActions: RequirementAction[]
}

/** A document the viewer can read. Clinical rows a viewer can't read are left out (D7), never sent as restricted. */
export type UploadedDocument = {
  id: number
  fileName: string
  documentType: string
  contentType: string
  sizeBytes: number
  stage: DocumentStage
  uploadedBy: string | null
  uploadedAt: string
  documentStatus: 'Current' | 'Superseded'
  /** Null for a document that isn't reviewed (later stages). */
  verification: DocumentVerificationStatus | null
  badge: DocumentBadge
  /** A release document (R12, F4), as on the Overview. */
  final: boolean
  replacesId: number | null
  /** Sent back on Verify, Reject and Replace. */
  version: number
  allowedActions: DocumentRowAction[]
}

export type VerificationRow = {
  attachmentId: number
  documentType: string
  fileName: string
  status: DocumentVerificationStatus
  reviewedBy: string | null
  reviewedAt: string | null
  /** Marked Verified by the migration for a request already past approval, with no reviewer. */
  backfilled: boolean
}

export type MissingPendingRow = {
  kind: MissingPendingKind
  requirementId?: number
  attachmentId?: number
  documentTypeId: number
  documentType: string
  /** Under `documents.remarks.*`. */
  remark: TextKey | null
  resolve: ResolveAction | null
}

/** A section that failed to build comes as `{ type, error: true }`; the others still render. */
type Section<T extends string, D> = { type: T; data: D; error?: false } | { type: T; error: true }

/** Each section's data, by its type (section 14.1). */
export type DocumentsTabSectionData = {
  requiredDocumentsChecklist: { purpose: string; requirements: DocumentRequirement[] }
  uploadedDocuments: { documents: UploadedDocument[]; history: boolean; supersededCount: number }
  documentVerification: { rows: VerificationRow[] }
  missingPendingDocuments: { rows: MissingPendingRow[] }
  complianceNotes: { notes: TextKey[] }
  workflowTimeline: { timeline: OverviewTimelineItem[] }
  nextAction: NextAction
}

export type DocumentsTabSectionType = keyof DocumentsTabSectionData

export type DocumentsTabSection = { [T in DocumentsTabSectionType]: Section<T, DocumentsTabSectionData[T]> }[DocumentsTabSectionType]

/** GET /{id}/documents[?history=true] (section 14.2). */
export type DocumentsTabSections = {
  layout: 'default'
  allowedActions: 'upload'[]
  sections: DocumentsTabSection[]
}

/** A verify, reject, replace, applicability or requirement upload answer: the document (the new one, for a replace) or the requirement. */
export type ReviewDone = { id: number; state: string; version: number }

export type RejectionReason = { code: string; name: string; requiresText: boolean }

/** The review endpoints' problem codes (section 14.3). */
export type DocumentReviewProblemCode =
  | 'own-upload'
  | 'not-pending-review'
  | 'superseded'
  | 'not-replaceable'
  | 'not-conditional'
  | 'stale-version'
  | 'review-closed'
  | 'request-closed'
  | 'idempotency-key-reused'
