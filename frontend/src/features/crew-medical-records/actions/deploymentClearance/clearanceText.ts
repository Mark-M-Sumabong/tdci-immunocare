import type { StatusTone } from '../../../../components/feedback/StatusBadge.tsx'
import { hasText } from '../../../../i18n/i18n.ts'
import { formatDate } from '../../../../utils/format.ts'
import { ApiProblem, describeProblem } from '../../../medical-requests/services/http.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { hasErrors } from '../../create/recordForm.ts'
import { codeText, rt } from '../../hub/recordsText.ts'
import type { Clearance, ClearanceStatus } from './types.ts'

/** A text under `crewMedicalRecords.actions.clearance.*`. */
export const clt = (key: string, options?: Record<string, unknown>) => rt(`actions.clearance.${key}`, options)

export const dayText = (date: string | null | undefined) => (date ? formatDate(date) : rt('none'))

const STATUS_TONES: Record<ClearanceStatus, StatusTone> = {
  draft: 'neutral',
  'pending-approval': 'info',
  approved: 'info',
  issued: 'success',
  rejected: 'danger',
  withdrawn: 'neutral',
  revoked: 'danger',
}
const VALIDITY_TONES: Record<string, StatusTone> = { valid: 'success', 'not-yet-valid': 'info', expired: 'warning', revoked: 'danger', 'not-valid': 'danger' }

/** A clearance's badge: once issued, whether it holds now says more than its status. */
export function statusBadge({ status, validity }: Pick<Clearance, 'validity'> & { status: string }): { label: string; tone: StatusTone } {
  return validity
    ? { label: codeText('actions.clearance.validity', validity), tone: VALIDITY_TONES[validity] ?? 'neutral' }
    : { label: codeText('actions.clearance.statuses', status), tone: STATUS_TONES[status as ClearanceStatus] ?? 'neutral' }
}

export const officerText = (name: string | null | undefined, title: string | null | undefined) =>
  !name ? rt('none') : title ? clt('details.approverOption', { name, title }) : name

export type ClearanceProblem = {
  /** `reload`: it changed meanwhile. */
  kind: 'fields' | 'reload' | 'error'
  text: string
}

const RELOAD = ['stale-version', 'clearance-closed', 'already-issued', 'not-ready', 'approver-not-available', 'clearance-open']

export function clearanceFieldErrors(error: unknown): FieldErrors | null {
  return error instanceof ApiProblem && error.kind === 'validation' && hasErrors(error.fieldErrors) ? error.fieldErrors : null
}

export function clearanceProblem(error: unknown): ClearanceProblem {
  if (clearanceFieldErrors(error)) return { kind: 'fields', text: clt('problems.fields') }
  if (error instanceof ApiProblem) {
    if (error.code && hasText(`crewMedicalRecords.actions.clearance.problems.${error.code}`)) {
      return { kind: RELOAD.includes(error.code) ? 'reload' : 'error', text: clt(`problems.${error.code}`) }
    }
    if (error.kind === 'not-found') return { kind: 'error', text: clt('problems.gone') }
  }
  return { kind: 'error', text: clt('problems.failed', { message: describeProblem(error) }) }
}
