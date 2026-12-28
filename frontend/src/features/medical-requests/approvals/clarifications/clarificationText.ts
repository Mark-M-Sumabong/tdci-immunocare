import type { StatusTone } from '../../../../components/feedback/StatusBadge.tsx'
import { hasText, t } from '../../../../i18n/i18n.ts'
import { formatCount } from '../../../../utils/format.ts'
import { fieldText } from '../../detail/actions/edit/editForm.ts'
import { alreadyDecided } from '../../detail/detailText.ts'
import { ApiProblem, describeProblem } from '../../services/http.ts'
import { checkDetail, durationText } from '../queue/queueText.ts'
import type { ApprovalCheck, ApprovalTimeLeft, ClarificationItem, ClarificationOptions, Revision } from '../types.ts'

/** A text under `medicalRequests.approvals.clarifications.*`. */
export function clt(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.approvals.clarifications.${key}`, options)
}

const has = (key: string) => hasText(`medicalRequests.approvals.clarifications.${key}`)

/** A counted text; the number is shown with its thousands separators. */
export function clarificationCount(key: string, count: number, options?: Record<string, unknown>): string {
  return clt(key, { ...options, count, formatted: formatCount(count) })
}

const TONES: Record<ClarificationItem['status'], StatusTone> = { Draft: 'neutral', Open: 'warning', Answered: 'info', Closed: 'neutral', Withdrawn: 'neutral' }

export function clarificationBadge(status: ClarificationItem['status']): { label: string; tone: StatusTone } {
  return { label: clt(`status.${status}`), tone: TONES[status] }
}

export const nameOr = (name: string | null | undefined) => name ?? clt('someone')

/** "3h left to answer", or "Overdue by 2h". */
export function answerTime(time: ApprovalTimeLeft): string {
  const duration = durationText(time.minutes, time.minutesPerDay)
  return time.overdue ? t('medicalRequests.approvals.queue.time.overdue', { time: duration }) : clt('time.left', { time: duration })
}

/** What the request's own details suggest asking about: every check that doesn't pass, in the checklist's order. */
export function recommendations(checks: readonly ApprovalCheck[]): { key: string; text: string; detail: string }[] {
  return checks
    .filter((check) => (check.state === 'Warning' || check.state === 'Fail') && has(`recommendation.checks.${check.key}`))
    .map((check) => ({ key: check.key, text: clt(`recommendation.checks.${check.key}`), detail: checkDetail(check) }))
}

/** "Response required within 1 business day"; office hours when it isn't whole days. */
export function respondWithin({ responseWorkingHours, hoursPerWorkingDay }: Pick<ClarificationOptions, 'responseWorkingHours' | 'hoursPerWorkingDay'>): string {
  return responseWorkingHours % hoursPerWorkingDay === 0
    ? clt('send.respondIn', { count: responseWorkingHours / hoursPerWorkingDay })
    : clt('send.respondInHours', { count: responseWorkingHours })
}

/** The rows of the before-and-after table. A unit's and a vessel's names come as they are. */
export function revisionRows(revision: Revision): { field: string; before: string | null; after: string | null }[] {
  const text = (field: string, value: string | null) => fieldText(field, { value })
  return revision.fields.map(({ field, before, after }) => ({ field, before: text(field, before), after: text(field, after) }))
}

export function documentChange({ documentType, replaces }: Revision['documents'][number]): string {
  return clt(replaces ? 'revision.replaced' : 'revision.added', { type: documentType })
}

// ---- Refusals ----

export type ClarificationProblem = {
  message: string | null
  fieldErrors: Record<string, string>
  /** No answer came back: the next attempt reuses the key, so nothing is sent twice. */
  keepKey: boolean
  /** Something changed meanwhile: what is shown is read again. */
  changed: boolean
  code: string | null
}

/** What a dialog shows for a refusal; `fields` are those it can show a message beside. */
export function classifyClarificationProblem(error: unknown, fields: readonly string[]): ClarificationProblem {
  const problem = (message: string | null, more: Partial<ClarificationProblem> = {}): ClarificationProblem => ({
    message,
    fieldErrors: {},
    keepKey: false,
    changed: false,
    code: error instanceof ApiProblem ? error.code : null,
    ...more,
  })
  const coded = (fallback: string) => clt(error instanceof ApiProblem && error.code && has(`problems.${error.code}`) ? `problems.${error.code}` : `problems.${fallback}`)
  if (!(error instanceof ApiProblem)) {
    return problem(clt('problems.noAnswer', { message: describeProblem(error) }), { keepKey: true })
  }
  switch (error.kind) {
    case 'validation': {
      const entries = Object.entries(error.fieldErrors).flatMap(([field, messages]) => (messages?.[0] ? [[field, messages[0]] as const] : []))
      const shown = entries.filter(([field]) => fields.includes(field))
      const rest = entries.filter(([field]) => !fields.includes(field)).map(([, message]) => message)
      return problem(rest.length > 0 ? rest.join(' ') : shown.length > 0 ? null : clt('problems.failed', { message: error.message }), { fieldErrors: Object.fromEntries(shown) })
    }
    case 'forbidden':
      return problem(coded('forbidden'))
    case 'not-found':
      return problem(clt('problems.notFound'), { changed: true })
    case 'conflict':
      return problem(error.decided ? alreadyDecided(error.decided) : coded('conflict'), { changed: true })
    default:
      return error.status >= 500
        ? problem(clt('problems.noAnswer', { message: error.message }), { keepKey: true })
        : problem(clt('problems.failed', { message: error.message }))
  }
}
