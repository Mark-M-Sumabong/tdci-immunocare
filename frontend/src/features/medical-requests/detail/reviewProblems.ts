import { ApiProblem, describeProblem } from '../services/http.ts'
import { docText } from './documentReviewText.ts'

export type ReviewProblemOutcome = {
  message: string | null
  fieldErrors: Record<string, string>
  /** No answer came back: the next attempt reuses the key. */
  keepKey: boolean
  changed: boolean
}

const CLOSED_CODES = new Set(['review-closed', 'request-closed'])

/** Maps a review endpoint's refusal (section 14.3) to what a dialog shows; shared by the reason dialog and the upload dialogs. */
export function classifyReviewProblem(error: unknown, fields: readonly string[]): ReviewProblemOutcome {
  const text = (key: string, options?: Record<string, unknown>) => docText(`reasonDialog.problems.${key}`, options)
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
      return Object.keys(fieldErrors).length > 0 ? outcome(null, { fieldErrors }) : outcome(text('failed', { message: error.message }))
    }
    case 'forbidden':
      return outcome(text(error.code === 'own-upload' ? 'ownUpload' : 'forbidden'))
    case 'not-found':
      return outcome(text('notFound'), { changed: true })
    case 'conflict':
      // not-pending-review, superseded, not-replaceable, not-conditional, stale-version, a reused key, or closed.
      return outcome(text(error.code !== null && CLOSED_CODES.has(error.code) ? 'closed' : 'changed'), { changed: true })
    default:
      return error.status >= 500
        ? outcome(text('noAnswer', { message: error.message }), { keepKey: true })
        : outcome(text('failed', { message: error.message }))
  }
}
