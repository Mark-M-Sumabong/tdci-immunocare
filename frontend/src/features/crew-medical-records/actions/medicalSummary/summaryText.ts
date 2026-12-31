import type { StatusTone } from '../../../../components/feedback/StatusBadge.tsx'
import { hasText } from '../../../../i18n/i18n.ts'
import { formatDate } from '../../../../utils/format.ts'
import { ApiProblem, describeProblem } from '../../../medical-requests/services/http.ts'
import { codeText, rt } from '../../hub/recordsText.ts'
import type { SummaryAction, SummaryAssessment, SummaryDue, SummaryInsight } from './types.ts'

/** A text under `crewMedicalRecords.actions.summary.*`. */
export const st = (key: string, options?: Record<string, unknown>) => rt(`actions.summary.${key}`, options)

// The same words as the PDF's.
export const readyText = (readiness: string) =>
  st(readiness === 'ready-for-onboarding' ? 'ready' : readiness === 'ready-with-restrictions' ? 'readyWithRestrictions' : 'notReady')
export const readyTone = (readiness: string): StatusTone =>
  readiness === 'ready-for-onboarding' ? 'success' : readiness === 'ready-with-restrictions' ? 'warning' : 'danger'

export const dateText = (date: string | null | undefined) => (date ? formatDate(date) : rt('none'))
const daysText = (days: number) => st('days', { count: days })
/** "Aug 1, 2027 (213 days left)". */
export const dueText = (due: SummaryDue | null) => (due ? `${formatDate(due.date)} (${daysText(due.days)})` : rt('none'))
export const periodText = (period: { from: string; to: string }) => st('period', { from: formatDate(period.from), to: formatDate(period.to) })

/** An insight's sentence; null for a code this screen doesn't know. */
export function summaryInsightText({ code, values }: SummaryInsight): string | null {
  if (!hasText(`crewMedicalRecords.actions.summary.insight.${code}`) && !hasText(`crewMedicalRecords.actions.summary.insight.${code}_other`)) return null
  const { certificate, count, total, date, days, status } = values
  return st(`insight.${code}`, {
    certificate,
    total,
    ...(count === undefined ? {} : { count: Number(count) }),
    ...(status ? { status: codeText('medicalStatus', status) } : {}),
    ...(date ? { date: formatDate(date) } : {}),
    ...(days === undefined ? {} : { left: daysText(Number(days)) }),
  })
}

export function actionText({ code, certificate, due }: SummaryAction): string {
  const key = code === 'renew' && due ? 'renewBy' : code
  return hasText(`crewMedicalRecords.actions.summary.action.${key}`) ? st(`action.${key}`, { certificate, date: dateText(due) }) : code
}

export const isFlagged = ({ result }: SummaryAssessment) => result === 'Flagged'

/** The result as recorded, or that there is none. */
export function assessmentText(assessment: SummaryAssessment): string {
  const { result, resultName } = assessment
  if (!result && !resultName) return st('notRecorded')
  const status = result ? codeText('testResult', result) : ''
  if (!resultName) return status
  return isFlagged(assessment) && resultName.toLowerCase() !== status.toLowerCase() ? `${resultName} (${status.toLowerCase()})` : resultName
}

/** A refusal in this page's words; the API's own otherwise. */
export function summaryProblem(error: unknown): string {
  if (error instanceof ApiProblem) {
    if (error.code && hasText(`crewMedicalRecords.actions.summary.problems.${error.code}`)) return st(`problems.${error.code}`)
    if (error.kind === 'not-found') return st('problems.gone')
  }
  return st('problems.failed', { message: describeProblem(error) })
}
