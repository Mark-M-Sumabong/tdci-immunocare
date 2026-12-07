import type { StatusTone } from '../../components/feedback/StatusBadge.tsx'
import { t } from '../../i18n/i18n.ts'
import type { MedicalRequestStatus } from './types/medicalRequest.ts'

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
