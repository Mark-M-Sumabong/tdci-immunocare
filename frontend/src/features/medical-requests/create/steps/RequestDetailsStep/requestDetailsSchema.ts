import { t } from '../../../../../i18n/i18n.ts'
import { FieldKey, Limits, type FieldErrors } from '../../../types/medicalRequest.ts'
import type { RequestDetailsValues } from '../../wizard/formModel.ts'

/**
 * Step 1's rules, the same as the API's (docs/architecture/medical-request-draft.md, section 5), with the same
 * field keys and messages. The browser checks them before saving so most mistakes show at once; the API checks them
 * again (and whether the crew member, purpose, unit and assignment are available), and its errors land on the same
 * fields.
 */
export function validateRequestDetails(values: RequestDetailsValues, today: string): FieldErrors {
  const errors: Record<string, string[]> = {}
  const add = (key: string, message: string) => {
    ;(errors[key] ??= []).push(message)
  }

  if (!values.requestType) {
    add(FieldKey.RequestType, t('medicalRequests.create.validation.requestType'))
  } else if (values.requestType === 'Other') {
    const otherText = values.requestTypeOtherText.trim()
    if (otherText.length === 0) {
      add(FieldKey.RequestTypeOtherText, t('medicalRequests.create.validation.requestTypeOtherText'))
    } else if (otherText.length > Limits.RequestTypeOtherText) {
      add(FieldKey.RequestTypeOtherText, t('medicalRequests.create.validation.tooLong', { max: Limits.RequestTypeOtherText }))
    }
  }

  if (!values.crewMember) {
    add(FieldKey.CrewMemberId, t('medicalRequests.create.validation.crewMemberId'))
  }

  if (values.purposeId === null) {
    add(FieldKey.PurposeId, t('medicalRequests.create.validation.purposeId'))
  }

  if (!values.priority) {
    add(FieldKey.Priority, t('medicalRequests.create.validation.priority'))
  }

  if (values.requestingUnitId === null) {
    add(FieldKey.RequestingUnitId, t('medicalRequests.create.validation.requestingUnitId'))
  }

  if (!isIsoDate(values.targetCompletionDate)) {
    add(FieldKey.TargetCompletionDate, t('medicalRequests.create.validation.targetCompletionDate'))
  } else if (values.targetCompletionDate < today) {
    // ISO dates compare correctly as text.
    add(FieldKey.TargetCompletionDate, t('medicalRequests.create.validation.targetDateInPast'))
  }

  if (values.remarks.trim().length > Limits.Remarks) {
    add(FieldKey.Remarks, t('medicalRequests.create.validation.tooLong', { max: Limits.Remarks }))
  }

  return errors
}

function isIsoDate(value: string): boolean {
  return /^\d{4}-\d{2}-\d{2}$/.test(value) && !Number.isNaN(Date.parse(`${value}T00:00:00Z`))
}

/**
 * Today in the browser's time zone, as "yyyy-MM-dd". The API judges "not in the past" in the client company's time
 * zone; near midnight the two can differ by a day, and then the API's answer is the one shown.
 */
export function localToday(now: Date = new Date()): string {
  const month = String(now.getMonth() + 1).padStart(2, '0')
  const day = String(now.getDate()).padStart(2, '0')
  return `${now.getFullYear()}-${month}-${day}`
}

/** The wizard's fields in screen order (Steps 1 to 3): the first one with an error gets focus after a failed save. */
export const FIELD_ORDER: readonly string[] = [
  FieldKey.RequestType,
  FieldKey.RequestTypeOtherText,
  FieldKey.CrewMemberId,
  FieldKey.PurposeId,
  FieldKey.DeploymentId,
  FieldKey.Priority,
  FieldKey.RequestingUnitId,
  FieldKey.TargetCompletionDate,
  FieldKey.Remarks,
  FieldKey.ClinicId,
  FieldKey.AppointmentDate,
  FieldKey.AppointmentStartTime,
  FieldKey.ScheduleWarningsAcknowledged,
]

/** The id of a field's control (or the name of a radio group): "mr-" + its field key. */
export function fieldControlId(key: string): string {
  return `mr-${key}`
}

/** Moves keyboard focus to the first field that has an error. Returns false when none of them is on screen. */
export function focusFirstError(errors: FieldErrors): boolean {
  const key = FIELD_ORDER.find((k) => errors[k]?.length) ?? Object.keys(errors).find((k) => errors[k]?.length)
  if (!key) {
    return false
  }
  const id = fieldControlId(key)
  const target =
    document.getElementById(id) ??
    document.querySelector<HTMLElement>(`input[name="${id}"]:checked`) ??
    document.querySelector<HTMLElement>(`input[name="${id}"]`)
  if (!target) {
    return false
  }
  target.focus()
  return true
}
