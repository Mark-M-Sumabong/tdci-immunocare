import { t } from '../../../../../i18n/i18n.ts'
import { formatDate, formatTime } from '../../../create/format.ts'
import { parseShare } from '../../../create/wizard/formModel.ts'
import { Limits, type CoverageType, type MedicalRequestPriority } from '../../../types/medicalRequest.ts'
import { at } from '../actionText.ts'
import type { ChangeRequest, ChangedField, EditField, EditPayload, EditPreview } from '../types.ts'

// The Edit form's values and rules (medical-request-actions.md, Part 2, decision 5). Pure. What may be edited, what is
// material and what a change would do come from the server's preview; this only compares and formats.

export const EDITABLE_FIELDS = ['priority', 'requestingUnitId', 'deploymentId', 'remarks', 'coverageType', 'companySharePercent'] as const

export type EditableField = (typeof EDITABLE_FIELDS)[number]

/** Every value as the form holds it: text, '' for none. */
export type EditValues = Record<EditableField, string>

export type EditFormState = { values: EditValues; reasonCode: string; reasonText: string }

export const REASON_TEXT_MAX = 500

type Fields = readonly EditField[]

/** The request's values as they stand. */
export function valuesOf(fields: Fields): EditValues {
  const value = (name: EditableField) => fields.find((field) => field.field === name)?.before.value ?? ''
  return {
    priority: value('priority'),
    requestingUnitId: value('requestingUnitId'),
    deploymentId: value('deploymentId'),
    remarks: value('remarks'),
    coverageType: value('coverageType'),
    companySharePercent: value('companySharePercent'),
  }
}

/** What the form starts from: the request, with the viewer's draft over it. */
export function initialForm(preview: EditPreview, draft: ChangeRequest | null): EditFormState {
  const values = valuesOf(preview.fields)
  for (const change of draft?.changes ?? []) {
    if (isEditable(change.field)) {
      values[change.field] = change.after.value ?? ''
    }
  }
  return { values, reasonCode: draft?.reasonCode ?? '', reasonText: draft?.reasonText ?? '' }
}

export function isEditable(field: string): field is EditableField {
  return (EDITABLE_FIELDS as readonly string[]).includes(field)
}

/** Equal once saved: remarks are trimmed, and a share counts only for Partially Covered. */
function saved(values: EditValues): EditValues {
  return {
    ...values,
    remarks: values.remarks.trim(),
    companySharePercent: values.coverageType === 'PartiallyCovered' ? values.companySharePercent.trim() : '',
  }
}

/** The fields that differ from the request, in the form's order. */
export function changedFields(values: EditValues, fields: Fields): EditableField[] {
  const now = saved(values)
  const before = saved(valuesOf(fields))
  return EDITABLE_FIELDS.filter((field) => now[field] !== before[field])
}

/** The payload: only the fields that change, so nothing else is ever touched. */
export function payloadOf(values: EditValues, fields: Fields): EditPayload {
  const now = saved(values)
  const payload: EditPayload = {}
  for (const field of changedFields(values, fields)) {
    switch (field) {
      case 'priority':
        payload.priority = now.priority as MedicalRequestPriority
        break
      case 'requestingUnitId':
        payload.requestingUnitId = now.requestingUnitId === '' ? null : Number(now.requestingUnitId)
        break
      case 'deploymentId':
        payload.deploymentId = now.deploymentId === '' ? null : Number(now.deploymentId)
        break
      case 'remarks':
        payload.remarks = now.remarks === '' ? null : now.remarks
        break
      case 'coverageType':
        payload.coverageType = now.coverageType as CoverageType
        break
      case 'companySharePercent': {
        // Leaving Partially Covered drops the share on the server; an empty or unreadable one isn't sent.
        const share = parseShare(now.companySharePercent)
        if (share !== null) {
          payload.companySharePercent = share
        }
        break
      }
    }
  }
  return payload
}

/** Whether the change has to be approved: any field that changes is material in the request's status. */
export function isMaterial(changed: readonly string[], fields: Fields): boolean {
  return fields.some((field) => field.rule === 'Material' && changed.includes(field.field))
}

export function sameForm(a: EditFormState, b: EditFormState): boolean {
  return (
    a.reasonCode === b.reasonCode &&
    a.reasonText.trim() === b.reasonText.trim() &&
    EDITABLE_FIELDS.every((field) => saved(a.values)[field] === saved(b.values)[field])
  )
}

/**
 * The form after the request was loaded again: what the viewer had changed stays, over the request's new values, so an
 * upload or somebody else's change never undoes their work and is never undone by it.
 */
export function rebase(form: EditFormState, from: EditFormState, to: EditFormState): EditFormState {
  const values = { ...to.values }
  for (const field of EDITABLE_FIELDS) {
    if (form.values[field] !== from.values[field]) {
      values[field] = form.values[field]
    }
  }
  return {
    values,
    reasonCode: form.reasonCode !== from.reasonCode ? form.reasonCode : to.reasonCode,
    reasonText: form.reasonText !== from.reasonText ? form.reasonText : to.reasonText,
  }
}

export type EditErrors = Partial<Record<EditableField | 'reasonCode' | 'reasonText', string>>

const create = (key: string, options?: Record<string, unknown>) => t(`medicalRequests.create.${key}`, options)

/**
 * The checks that need no server, with the wizard's messages; the server repeats them and adds its own (an inactive
 * unit, a joining date before the appointment). A draft may be incomplete, so only what couldn't be saved is refused.
 */
export function validateForm(form: EditFormState, fields: Fields, draft = false): EditErrors {
  const { values } = form
  const errors: EditErrors = {}
  if (values.requestingUnitId === '') {
    errors.requestingUnitId = create('validation.requestingUnitId')
  }
  if (values.remarks.trim().length > Limits.Remarks) {
    errors.remarks = create('validation.tooLong', { max: Limits.Remarks })
  }
  if (values.coverageType === 'PartiallyCovered') {
    const typed = values.companySharePercent.trim()
    const share = parseShare(typed)
    if (typed === '') {
      if (!draft) {
        errors.companySharePercent = create('serviceCoverage.validation.enterShare')
      }
    } else if (share === null || share < Limits.MinCompanySharePercent || share > Limits.MaxCompanySharePercent) {
      errors.companySharePercent = create('serviceCoverage.validation.shareRange')
    }
  }
  if (form.reasonText.trim().length > REASON_TEXT_MAX) {
    errors.reasonText = create('validation.tooLong', { max: REASON_TEXT_MAX })
  } else if (!draft && form.reasonText.trim() === '' && needsReasonText(form, fields)) {
    errors.reasonText = at('edit.reason.required')
  }
  return errors
}

/** The justification is required for a material change, and to explain the reason "Other". */
export function needsReasonText(form: EditFormState, fields: Fields): boolean {
  return form.reasonCode === 'other' || isMaterial(changedFields(form.values, fields), fields)
}

/** A field's value for people: the name of an id, a translated choice, a formatted date or time; null when empty. */
export function fieldText(field: string, value: { value: string | null; label?: string | null } | null): string | null {
  if (!value?.value) {
    return null
  }
  switch (field) {
    case 'priority':
      return create(`details.priority.${value.value}`)
    case 'coverageType':
      return create(`serviceCoverage.coverage.${value.value}.label`)
    case 'companySharePercent':
      return `${value.value}%`
    case 'targetCompletionDate':
    case 'appointmentDate':
      return formatDate(value.value)
    case 'appointmentStartTime':
      return formatTime(value.value)
    default:
      return value.label ?? value.value
  }
}

/** The rows of a before-and-after table, from the preview or from a change request. */
export function previewChanges(fields: Fields): ChangedField[] {
  return fields.flatMap((field) => (field.after ? [{ field: field.field, before: field.before, after: field.after }] : []))
}
