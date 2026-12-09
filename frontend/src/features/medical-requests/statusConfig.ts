import type { StatusTone } from '../../components/feedback/StatusBadge.tsx'
import { t } from '../../i18n/i18n.ts'
import type { MedicalRequestStatus } from './types/medicalRequest.ts'
import type { MedicalClearance, MedicalResult, ProcedureStatus, ResultStatus } from './types/requestDetail.ts'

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
