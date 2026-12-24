import { formatTime } from '../../../create/format.ts'
import { at } from '../actionText.ts'
import type { CancellationPayload, CancellationPreview, ChangeReason, ChangeRequest, ImpactCheck } from '../types.ts'

// The Cancel form's values and rules, and its impact analysis (medical-request-actions.md, Part 2, decisions 13 and 14).
// Pure. The dates, the impact and the approvers all come from the server.

export type CancellationFormState = { reasonCode: string; effectiveDate: string; reasonText: string; chargesAcknowledged: boolean }

export type CancellationErrors = Partial<Record<keyof CancellationFormState, string>>

export const JUSTIFICATION_MAX = 500

type Dates = Pick<CancellationPreview, 'earliestEffectiveDate' | 'latestEffectiveDate' | 'chargesMayApply'>

/** What a stored cancellation asked for; the reason and justification are the change request's own. */
export function storedCancellation(payload: ChangeRequest['payload']): { effectiveDate: string | null; chargesAcknowledged: boolean } {
  const stored = (payload ?? {}) as Record<string, unknown>
  return {
    effectiveDate: typeof stored.effectiveDate === 'string' ? stored.effectiveDate : null,
    chargesAcknowledged: stored.chargesAcknowledged === true,
  }
}

/** The draft's values, or an empty form that takes effect today. */
export function initialForm(draft: Pick<ChangeRequest, 'payload' | 'reasonCode' | 'reasonText'> | null, preview: Dates): CancellationFormState {
  const stored = draft ? storedCancellation(draft.payload) : null
  return {
    reasonCode: draft?.reasonCode ?? '',
    effectiveDate: stored ? (stored.effectiveDate ?? '') : preview.earliestEffectiveDate,
    reasonText: draft?.reasonText ?? '',
    chargesAcknowledged: stored?.chargesAcknowledged ?? false,
  }
}

export function sameForm(a: CancellationFormState, b: CancellationFormState): boolean {
  return (
    a.reasonCode === b.reasonCode &&
    a.effectiveDate === b.effectiveDate &&
    a.reasonText.trim() === b.reasonText.trim() &&
    a.chargesAcknowledged === b.chargesAcknowledged
  )
}

export function payloadOf(form: CancellationFormState): CancellationPayload {
  return { scope: 'entire', effectiveDate: form.effectiveDate || null, chargesAcknowledged: form.chargesAcknowledged }
}

/** Some reasons need a justification, and any does once the examination has started. */
export function needsJustification(form: Pick<CancellationFormState, 'reasonCode'>, preview: Pick<Dates, 'chargesMayApply'>, reasons: readonly ChangeReason[]): boolean {
  return preview.chargesMayApply || (reasons.find((reason) => reason.code === form.reasonCode)?.requiresNote ?? false)
}

/** What must be filled in before submitting. A draft may stay incomplete. */
export function validateForm(form: CancellationFormState, preview: Dates, reasons: readonly ChangeReason[]): CancellationErrors {
  const errors: CancellationErrors = {}
  if (form.reasonCode === '') {
    errors.reasonCode = at('cancel.problems.reason')
  }
  // ISO dates compare as text.
  if (form.effectiveDate === '') {
    errors.effectiveDate = at('cancel.problems.date')
  } else if (form.effectiveDate < preview.earliestEffectiveDate) {
    errors.effectiveDate = at('cancel.problems.datePast')
  } else if (preview.latestEffectiveDate !== null && form.effectiveDate > preview.latestEffectiveDate) {
    errors.effectiveDate = at('cancel.problems.dateLate')
  }
  if (form.reasonText.trim() === '' && needsJustification(form, preview, reasons)) {
    errors.reasonText = at('cancel.problems.justification')
  }
  if (preview.chargesMayApply && !form.chargesAcknowledged) {
    errors.chargesAcknowledged = at('cancel.problems.charges')
  }
  return errors
}

/** The checks with what their texts depend on: whether there is an appointment, and whether its slot is freed. */
export function cancellationImpact(checks: readonly ImpactCheck[]): ImpactCheck[] {
  return checks.map((check) => {
    const { time, slot, clinic } = check.params ?? {}
    switch (check.key) {
      case 'clinic-schedule':
        return { ...check, params: clinic ? { ...check.params, ...(time ? { time: formatTime(time) } : {}) } : { reason: 'none' } }
      case 'resources':
        return { ...check, params: { reason: slot ?? 'none' } }
      default:
        return check
    }
  })
}
