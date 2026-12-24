import { ApiProblem, describeProblem } from '../../services/http.ts'
import type { ReviewProblemOutcome } from '../reviewProblems.ts'
import { at } from './actionText.ts'

/** The 409 codes with their own text; any other shows the API's sentence, which already says what to do. */
const CONFLICT_TEXTS: Record<string, string> = {
  'stale-version': 'changed',
  'approval-finished': 'finished',
  'step-not-active': 'finished',
  'not-pending': 'finished',
  'request-closed': 'requestClosed',
  // Only at an approval: submitting checks the slot as a field instead.
  'slot-taken': 'slotTaken',
}

const FORBIDDEN_TEXTS: Record<string, string> = {
  'own-change-request': 'ownChangeRequest',
  'not-approver': 'notApprover',
  'not-yours': 'notYours',
  'not-recipient': 'notRecipient',
}

/** Maps a change request command's refusal (medical-request-actions.md, section 11) to what a dialog shows. */
export function classifyActionProblem(error: unknown, fields: readonly string[]): ReviewProblemOutcome {
  const text = (key: string, options?: Record<string, unknown>) => at(`problems.${key}`, options)
  const outcome = (message: string | null, more: Partial<ReviewProblemOutcome> = {}): ReviewProblemOutcome => ({
    message,
    fieldErrors: {},
    keepKey: false,
    changed: false,
    ...more,
  })
  if (!(error instanceof ApiProblem)) {
    return outcome(text('noAnswer', { message: describeProblem(error) }), { keepKey: true })
  }
  switch (error.kind) {
    case 'validation': {
      const fieldErrors: Record<string, string> = {}
      for (const field of fields) {
        const first = error.fieldErrors[field]?.[0]
        if (first) {
          fieldErrors[field] = first
        }
      }
      return Object.keys(fieldErrors).length > 0
        ? outcome(null, { fieldErrors })
        : outcome(text('failed', { message: Object.values(error.fieldErrors).flat()[0] ?? error.message }))
    }
    case 'forbidden':
      return outcome(text(FORBIDDEN_TEXTS[error.code ?? ''] ?? 'forbidden'))
    case 'not-found':
      return outcome(text('notFound'), { changed: true })
    case 'conflict': {
      const known = CONFLICT_TEXTS[error.code ?? '']
      return outcome(known ? text(known) : error.message, { changed: true })
    }
    default:
      return error.status >= 500
        ? outcome(text('noAnswer', { message: error.message }), { keepKey: true })
        : outcome(text('failed', { message: error.message }))
  }
}
