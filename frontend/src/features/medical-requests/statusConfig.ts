import type { StatusTone } from '../../components/feedback/StatusBadge.tsx'
import { t } from '../../i18n/i18n.ts'
import type { MedicalRequestPriority, MedicalRequestStatus } from './types/medicalRequest.ts'
import type { ClearanceReadiness, FinalStatus, MedicalClearance, MedicalResult, ProcedureStatus, ResultStatus } from './types/requestDetail.ts'

/** How each status of the API is shown (section 14.3): the label's text key and the badge's tone. */
const TONES: Record<MedicalRequestStatus, StatusTone> = {
  Draft: 'neutral',
  PendingApproval: 'warning',
  Approved: 'info',
  Rejected: 'danger',
  Scheduled: 'info',
  InProgress: 'info',
  ForReview: 'warning',
  Completed: 'success',
  Cancelled: 'neutral',
}

/** The status's label, e.g. PendingApproval → "Pending Approval". */
export function statusLabel(status: MedicalRequestStatus): string {
  return t(`medicalRequests.create.submit.status.${status}`)
}

export function statusTone(status: MedicalRequestStatus): StatusTone {
  return TONES[status]
}

/**
 * How a request's priority is shown (medical-request-approvals.md, A4): Critical in red, Urgent in amber, Standard in
 * grey. The label always says which.
 */
const PRIORITY_TONES: Record<MedicalRequestPriority, StatusTone> = {
  Critical: 'danger',
  Urgent: 'warning',
  Standard: 'neutral',
}

export function priorityTone(priority: MedicalRequestPriority): StatusTone {
  return PRIORITY_TONES[priority]
}

/**
 * How a procedure's status is shown (S4, M4): booked in blue, under way in amber, done in green; waived, not required
 * and the evaluation still to come in grey. The label always says which, so colour is never the only cue.
 */
const PROCEDURE_TONES: Record<ProcedureStatus, StatusTone> = {
  Pending: 'neutral',
  Scheduled: 'info',
  InProgress: 'warning',
  Completed: 'success',
  Waived: 'neutral',
  NotRequired: 'neutral',
}

/** The procedure status's label, e.g. Pending → "Pending". */
export function procedureStatusLabel(status: ProcedureStatus): string {
  return t(`medicalRequests.detail.procedureStatus.${status}`)
}

export function procedureStatusTone(status: ProcedureStatus): StatusTone {
  return PROCEDURE_TONES[status]
}

/**
 * How the outcome is shown (R4): fit and cleared in green, restrictions in amber, unfit and not cleared in red, still
 * pending in blue. The label always says which.
 */
const MEDICAL_RESULT_TONES: Record<MedicalResult, StatusTone> = {
  FitToWork: 'success',
  FitWithRestrictions: 'warning',
  Unfit: 'danger',
  PendingFurtherEvaluation: 'info',
}

const CLEARANCE_TONES: Record<MedicalClearance, StatusTone> = {
  Cleared: 'success',
  ConditionallyCleared: 'warning',
  NotCleared: 'danger',
  Pending: 'info',
}

const RESULT_STATUS_TONES: Record<ResultStatus, StatusTone> = {
  Cleared: 'success',
  Flagged: 'warning',
}

/** The medical result's label, e.g. FitToWork → "Fit to Work". */
export function medicalResultLabel(result: MedicalResult): string {
  return t(`medicalRequests.detail.medicalResult.${result}`)
}

export function medicalResultTone(result: MedicalResult): StatusTone {
  return MEDICAL_RESULT_TONES[result]
}

/** The clearance's label, e.g. ConditionallyCleared → "Conditionally Cleared". */
export function clearanceLabel(clearance: MedicalClearance): string {
  return t(`medicalRequests.detail.clearance.${clearance}`)
}

export function clearanceTone(clearance: MedicalClearance): StatusTone {
  return CLEARANCE_TONES[clearance]
}

/** A test's result status's label: Cleared or Flagged. */
export function resultStatusLabel(status: ResultStatus): string {
  return t(`medicalRequests.detail.resultStatus.${status}`)
}

export function resultStatusTone(status: ResultStatus): StatusTone {
  return RESULT_STATUS_TONES[status]
}

/**
 * How the final status is shown (F1): Completed – Cleared in green, Completed – Cleared with Restrictions in amber,
 * Closed – Not Cleared in red. The label always says which.
 */
const FINAL_STATUS_TONES: Record<FinalStatus, StatusTone> = {
  cleared: 'success',
  'cleared-with-restrictions': 'warning',
  'not-cleared': 'danger',
}

/** The final status for a recorded clearance; Pending is never finalized. */
export function finalStatusOf(clearance: MedicalClearance): FinalStatus | null {
  switch (clearance) {
    case 'Cleared':
      return 'cleared'
    case 'ConditionallyCleared':
      return 'cleared-with-restrictions'
    case 'NotCleared':
      return 'not-cleared'
    default:
      return null
  }
}

/** The final status's label, e.g. not-cleared → "Closed – Not Cleared". */
export function finalStatusLabel(status: FinalStatus): string {
  return t(`medicalRequests.detail.finalStatus.${status}`)
}

export function finalStatusTone(status: FinalStatus): StatusTone {
  return FINAL_STATUS_TONES[status]
}

/**
 * How readiness is shown (F5): ready in green, ready with restrictions in amber, not ready in red, expired in amber
 * (a new request is needed). The label always says which.
 */
const READINESS_TONES: Record<ClearanceReadiness, StatusTone> = {
  'ready-for-onboarding': 'success',
  'ready-with-restrictions': 'warning',
  'not-ready': 'danger',
  expired: 'warning',
}

/** The readiness's label, e.g. ready-for-onboarding → "Ready for Onboarding". */
export function readinessLabel(readiness: ClearanceReadiness): string {
  return t(`medicalRequests.detail.readiness.${readiness}`)
}

export function readinessTone(readiness: ClearanceReadiness): StatusTone {
  return READINESS_TONES[readiness]
}

/** A test's result status in the final summary (F12): Cleared reads "Passed"; Flagged stays "Flagged". */
export function finalResultStatusLabel(status: ResultStatus): string {
  return t(`medicalRequests.detail.finalResultStatus.${status}`)
}
