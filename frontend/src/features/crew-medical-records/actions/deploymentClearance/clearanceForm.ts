import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import type { Clearance, ClearanceReadiness, ClearanceStep, ClearanceValues } from './types.ts'
import { clt, dayText } from './clearanceText.ts'

export const MAX_VESSEL = 100
export const MAX_RESTRICTIONS = 500
export const MAX_NOTE = 500

/** What the user fills in. An empty string is nothing chosen. */
export type ClearanceForm = {
  deploymentId: string
  deploymentType: string
  vessel: string
  joinDate: string
  endDate: string
  validFrom: string
  validUntil: string
  restrictions: string
  approverId: string
}

const pad = (value: number) => String(value).padStart(2, '0')

/** Some months later, on the month's last day where the day doesn't exist: the server's own rule. */
export function addMonths(date: string, months: number): string {
  const [year, month, day] = date.split('-').map(Number)
  const index = year * 12 + (month - 1) + months
  const [newYear, newMonth] = [Math.floor(index / 12), index % 12]
  const last = new Date(Date.UTC(newYear, newMonth + 1, 0)).getUTCDate()
  return `${newYear}-${pad(newMonth + 1)}-${pad(Math.min(day, last))}`
}

/** The latest Valid Until: the first required certificate's expiry, or the company's longest clearance. */
export function latestValidUntil(options: Pick<ClearanceReadiness, 'readiness' | 'maxMonths'>, validFrom: string): string {
  const longest = addMonths(validFrom, options.maxMonths)
  const expiry = options.readiness.certificatesValidUntil
  return expiry && expiry < longest ? expiry : longest
}

/** A new clearance starts with the crew member's next assignment, from today for as long as it may run. */
export function clearanceForm(options: ClearanceReadiness, clearance: Clearance | null): ClearanceForm {
  if (clearance) {
    return {
      deploymentId: clearance.deploymentId ? String(clearance.deploymentId) : '',
      deploymentType: clearance.deploymentType,
      vessel: clearance.vessel ?? '',
      joinDate: clearance.joinDate ?? '',
      endDate: clearance.endDate ?? '',
      validFrom: clearance.validFrom ?? '',
      validUntil: clearance.validUntil ?? '',
      restrictions: clearance.restrictions ?? '',
      // An officer who can't approve any more has to be chosen again.
      approverId: options.approvers.some((officer) => officer.id === clearance.approval?.officerId) ? String(clearance.approval?.officerId) : '',
    }
  }
  const [deployment] = options.deployments
  return {
    deploymentId: deployment ? String(deployment.id) : '',
    deploymentType: 'crew-change-onboarding',
    vessel: deployment?.vessel ?? '',
    joinDate: deployment?.joiningDate ?? '',
    endDate: '',
    validFrom: options.today,
    validUntil: latestValidUntil(options, options.today),
    restrictions: options.readiness.withRestrictions ? (options.restrictions ?? '') : '',
    approverId: options.approvers.length === 1 ? String(options.approvers[0].id) : '',
  }
}

/** Another first day moves a last day that was the latest possible along with it. */
export function withValidFrom(form: ClearanceForm, validFrom: string, options: ClearanceReadiness): ClearanceForm {
  const wasLatest = form.validFrom !== '' && form.validUntil === latestValidUntil(options, form.validFrom)
  return { ...form, validFrom, validUntil: validFrom && (wasLatest || !form.validUntil) ? latestValidUntil(options, validFrom) : form.validUntil }
}

export function clearanceValues(form: ClearanceForm, more: { version?: number; replacesId?: number | null } = {}): ClearanceValues {
  const entered = form.deploymentId === ''
  return {
    version: more.version ?? null,
    replacesId: more.replacesId ?? null,
    deploymentId: entered ? null : Number(form.deploymentId),
    deploymentType: form.deploymentType,
    vessel: entered ? form.vessel.trim() || null : null,
    joinDate: entered ? form.joinDate || null : null,
    endDate: form.endDate || null,
    validFrom: form.validFrom || null,
    validUntil: form.validUntil || null,
    restrictions: form.restrictions.trim() || null,
    approverId: form.approverId ? Number(form.approverId) : null,
  }
}

const STEP_FIELDS = {
  readiness: ['vessel', 'joinDate', 'endDate', 'deploymentId', 'deploymentType'],
  details: ['validFrom', 'validUntil', 'restrictions', 'approverId'],
} as const

/** The step a field is on, for an answer that refuses it. */
export function stepOf(errors: FieldErrors): ClearanceStep {
  return STEP_FIELDS.readiness.some((field) => errors[field]?.length) ? 'readiness' : 'details'
}

/** What is wrong or missing on a step. The server checks all of it again. */
export function checkStep(step: 'readiness' | 'details', form: ClearanceForm, options: ClearanceReadiness): FieldErrors {
  const wrong: Record<string, string | null> =
    step === 'readiness'
      ? {
          vessel: form.vessel.trim() ? null : clt('errors.vessel'),
          joinDate: form.joinDate ? null : clt('errors.joinDate'),
          endDate: form.endDate && form.joinDate && form.endDate < form.joinDate ? clt('errors.endBeforeJoin') : null,
        }
      : {
          validFrom: !form.validFrom ? clt('errors.validFrom') : form.validFrom < options.today ? clt('errors.past') : null,
          validUntil: untilProblem(form, options),
          restrictions: options.readiness.withRestrictions && !form.restrictions.trim() ? clt('errors.restrictions') : null,
          approverId: form.approverId ? null : clt('errors.approver'),
        }
  return Object.fromEntries(Object.entries(wrong).flatMap(([field, text]) => (text ? [[field, [text]]] : [])))
}

function untilProblem(form: ClearanceForm, options: ClearanceReadiness): string | null {
  if (!form.validUntil) return clt('errors.validUntil')
  if (!form.validFrom) return null
  if (form.validUntil < form.validFrom) return clt('errors.beforeFrom')
  const latest = latestValidUntil(options, form.validFrom)
  return form.validUntil > latest ? clt('errors.tooLate', { date: dayText(latest) }) : null
}

/** Where an open clearance stands, as a step. */
export function stepOfStatus(clearance: Clearance): ClearanceStep {
  switch (clearance.status) {
    case 'draft':
      return 'readiness'
    case 'pending-approval':
      return 'approve'
    case 'approved':
      return 'document'
    default:
      return 'complete'
  }
}

export type ClearancePageStart = { id: number } | { crewId: number; replacesId: number | null }

/** `?replaces=` names the issued clearance a new one is for. */
export function readReplaces(search: string): number | null {
  const id = Number(new URLSearchParams(search).get('replaces'))
  return Number.isInteger(id) && id > 0 ? id : null
}
