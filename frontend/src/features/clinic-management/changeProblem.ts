import { ApiProblem, describeProblem } from '../medical-requests/services/http.ts'

/** A refusal that is about one field, though the answer doesn't name it. */
const CODE_FIELDS: Record<string, string> = { 'name-taken': 'name', 'has-appointments': 'timeZoneId' }

export type ChangeProblem<F extends string> = {
  fields: Partial<Record<F, string>>
  /** About the whole change; null when the fields say it all. */
  text: string | null
  /** No answer came, so it may have been saved: the next attempt must carry the same key. */
  keepKey: boolean
  code: string | null
}

/** What to show after a change of a clinic failed. `known` are the fields the form can show an error at. */
export function changeProblem<F extends string>(error: unknown, known: readonly F[]): ChangeProblem<F> {
  if (!(error instanceof ApiProblem) || error.kind === 'unavailable') {
    return { fields: {}, text: describeProblem(error), keepKey: true, code: null }
  }
  const fields: Partial<Record<F, string>> = {}
  for (const field of known) {
    const messages = CODE_FIELDS[error.code ?? ''] === field ? [error.message] : error.fieldErrors[field]
    if (messages?.length) fields[field] = messages.join(' ')
  }
  // One the form has no field for is said as it is, rather than lost.
  const other = Object.entries(error.fieldErrors).find(([field]) => !(known as readonly string[]).includes(field))?.[1]
  const text = other?.length ? other.join(' ') : Object.keys(fields).length > 0 ? null : error.message
  return { fields, text, keepKey: false, code: error.code }
}
