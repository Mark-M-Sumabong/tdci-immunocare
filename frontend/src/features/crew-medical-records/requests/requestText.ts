import type { StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { codeText, rt } from '../hub/recordsText.ts'
import type { RecordRequestRow, RequestStatus } from './types.ts'

/** A text under `crewMedicalRecords.requests.*`. */
export const qt = (key: string, options?: Record<string, unknown>) => rt(`requests.${key}`, options)

export const REQUEST_TONES: Record<RequestStatus, StatusTone> = {
  draft: 'neutral',
  open: 'info',
  waiting: 'warning',
  done: 'success',
  rejected: 'danger',
  cancelled: 'neutral',
}

/** What the row is: "Update request", or a record update's change and what it is about. */
export function whatText(row: RecordRequestRow): { title: string; about: string | null } {
  if (row.kind === 'request') return { title: qt('kind.request'), about: null }
  const subject = row.subject ?? (row.about ? qt(`about.${row.about}`) : null)
  return { title: row.changeType ? codeText('actions.update.types', row.changeType) : qt('kind.update'), about: [subject, row.number].filter(Boolean).join(' · ') || null }
}
