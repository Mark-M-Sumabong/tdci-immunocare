import type { StatusTone } from '../../components/feedback/StatusBadge.tsx'
import { t } from '../../i18n/i18n.ts'
import type { MedicalRequestStatus } from './types/medicalRequest.ts'
import type { ProcedureStatus } from './types/requestDetail.ts'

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

/** How a procedure's status is shown (S4): booked procedures in blue, the evaluation still to come in grey. */
const PROCEDURE_TONES: Record<ProcedureStatus, StatusTone> = {
  Scheduled: 'info',
  Pending: 'neutral',
}

/** The procedure status's label, e.g. Pending → "Pending". */
export function procedureStatusLabel(status: ProcedureStatus): string {
  return t(`medicalRequests.detail.procedureStatus.${status}`)
}

export function procedureStatusTone(status: ProcedureStatus): StatusTone {
  return PROCEDURE_TONES[status]
}
