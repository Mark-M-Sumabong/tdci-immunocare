import type { KeptValidation } from './StepProps.ts'

/** Step 5's own answers. They go with the creation; Save as Draft doesn't keep them. */
export type ReviewValues = {
  notes: string
  confirmed: boolean
  /** Whether the record does what the open update request asked for; null until answered. */
  fulfils: 'yes' | 'no' | null
}

export const EMPTY_REVIEW: ReviewValues = { notes: '', confirmed: false, fulfils: null }

/** Create Medical Record waits for the checks, the confirmation and the update request's answer. */
export function canCreate(review: ReviewValues, validation: KeptValidation, asksUpdate: boolean): boolean {
  return review.confirmed && !validation.busy && validation.value !== null && validation.value.result !== 'fail' && (!asksUpdate || review.fulfils !== null)
}
