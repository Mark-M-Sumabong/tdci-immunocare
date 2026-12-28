import type { ReviewProblemOutcome } from '../../detail/reviewProblems.ts'
import { ApiProblem, describeProblem } from '../../services/http.ts'
import { qt } from './queueText.ts'

/** Why a bulk action got no results. Each item's own refusal is a result, not a problem. */
export function classifyBulkProblem(error: unknown, fields: readonly string[] = []): ReviewProblemOutcome {
  const outcome = (message: string | null, more: Partial<ReviewProblemOutcome> = {}): ReviewProblemOutcome => ({
    message,
    fieldErrors: {},
    keepKey: false,
    changed: false,
    ...more,
  })
  // Some may be decided already: the list is read again, and the same key finds those decisions.
  const noAnswer = (message: string) => outcome(qt('bulk.noAnswer', { message }), { keepKey: true, changed: true })
  if (!(error instanceof ApiProblem)) {
    return noAnswer(describeProblem(error))
  }
  if (error.kind === 'forbidden') {
    return outcome(qt('bulk.forbidden'))
  }
  if (error.kind === 'validation') {
    const fieldErrors = Object.fromEntries(fields.flatMap((field) => (error.fieldErrors[field]?.[0] ? [[field, error.fieldErrors[field][0]]] : [])))
    return Object.keys(fieldErrors).length > 0
      ? outcome(null, { fieldErrors })
      : outcome(qt('bulk.failed', { message: Object.values(error.fieldErrors).flat()[0] ?? error.message }))
  }
  return error.status >= 500 ? noAnswer(error.message) : outcome(qt('bulk.failed', { message: error.message }))
}
