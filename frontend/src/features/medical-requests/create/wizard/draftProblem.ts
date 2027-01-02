import { t } from '../../../../i18n/i18n.ts'
import type { FieldErrors } from '../../types/medicalRequest.ts'

/** Something the user must know about the draft, shown above the step. */
export type DraftProblem =
  /** `counted`: the fields are on the screen, so the message follows them as they are fixed. */
  | { kind: 'fix-fields'; message: string; counted: boolean }
  /** Step 4's Next: a readiness rule failed (the Submission Readiness panel shows which). */
  | { kind: 'not-ready'; message: string }
  /** Someone saved the draft since it was loaded: offer to reload it. */
  | { kind: 'stale-version'; message: string }
  | { kind: 'not-a-draft'; message: string }
  | { kind: 'not-found'; message: string }
  /** The role doesn't allow creating requests: the save actions are hidden. */
  | { kind: 'forbidden'; message: string }
  | { kind: 'error'; message: string }

export function countFields(errors: FieldErrors): number {
  return Object.values(errors).filter((messages) => messages && messages.length > 0).length
}

/** The fix-fields message counts what is still to fix, and goes away with the last one. Other problems stay as they are. */
export function currentProblem(problem: DraftProblem | null, errors: FieldErrors): DraftProblem | null {
  if (problem?.kind !== 'fix-fields' || !problem.counted) {
    return problem
  }
  const count = countFields(errors)
  return count === 0 ? null : { ...problem, message: fixFieldsMessage(count) }
}

export function fixFieldsMessage(count: number): string {
  return t('medicalRequests.create.problems.fixFields', { count })
}
