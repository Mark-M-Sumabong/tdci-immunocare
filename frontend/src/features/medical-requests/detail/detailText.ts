import type { StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { t } from '../../../i18n/i18n.ts'
import type { RequestOrigin } from '../../../routes/appRoute.ts'
import { formatMoment } from '../create/format.ts'
import type { CoverageType, MedicalRequestKind, MedicalRequestPriority, MilestoneKey } from '../types/medicalRequest.ts'
import type { SlaStatus, SlaSummary } from '../types/requestDetail.ts'

/** A text under `medicalRequests.detail.*`. */
export function dt(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.detail.${key}`, options)
}

/** The breadcrumb's name of the list the request was opened from. */
export function listLabel(from: RequestOrigin | null | undefined): string {
  return dt(`breadcrumbs.${from === 'team' ? 'team' : from ? 'approvals' : 'myRequests'}`)
}

const SLA_TONES: Record<SlaStatus, StatusTone> = {
  NotStarted: 'neutral',
  OnTrack: 'success',
  AtRisk: 'warning',
  Breached: 'danger',
  Met: 'success',
  NotApplicable: 'neutral',
}

export function slaLabel(status: SlaStatus): string {
  return dt(`sla.${status}`)
}

export function slaTone(status: SlaStatus): StatusTone {
  return SLA_TONES[status]
}

/** The milestone's name, shared with Step 5's timeline. */
export function milestoneLabel(key: MilestoneKey): string {
  return t(`medicalRequests.create.submit.timeline.milestones.${key}.label`)
}

export function requestKindLabel(kind: MedicalRequestKind, otherText: string | null): string {
  return kind === 'Other' && otherText
    ? dt('overview.creation.requestTypeOther', { text: otherText })
    : t(`medicalRequests.create.details.requestType.${kind}.label`)
}

export function priorityLabel(priority: MedicalRequestPriority): string {
  return t(`medicalRequests.create.details.priority.${priority}`)
}

export function coverageLabel(coverage: { type: CoverageType; companySharePercent: number | null }): string {
  const label = t(`medicalRequests.create.serviceCoverage.coverage.${coverage.type}.label`)
  return coverage.type === 'PartiallyCovered' && coverage.companySharePercent !== null
    ? dt('overview.creation.coverageShare', { label, percent: coverage.companySharePercent })
    : label
}

const roleList = new Intl.ListFormat('en', { style: 'long', type: 'disjunction' })

/** "Medical Officer", "Medical Officer or Fleet Doctor"; "an authorized approver" when no role can approve. */
export function approverText(roles: readonly string[] | null): string {
  return roles && roles.length > 0 ? roleList.format(roles) : dt('overview.anApprover')
}

const oneDecimal = new Intl.NumberFormat('en', { minimumFractionDigits: 1, maximumFractionDigits: 1 })

/** The API's working days (already rounded down to one decimal), e.g. 1.4 → "1.4". */
export function formatDays(days: number): string {
  return oneDecimal.format(days)
}

/** The final turnaround against its target, signed: "−5.0 days", "+1.0 day". */
export function varianceDaysText(days: number): string {
  const count = Math.abs(days)
  return dt('overview.slaTurnaround.varianceDays', { count, sign: days > 0 ? '+' : days < 0 ? '−' : '', days: formatDays(count) })
}

/** The SLA's remaining time: days left, overdue, "Starts at approval" before it starts, or "—". */
export function remainingText(sla: Pick<SlaSummary, 'status' | 'remaining'>): string {
  if (sla.remaining) {
    const days = formatDays(sla.remaining.days)
    return sla.remaining.overdue ? dt('summary.overdueDays', { days }) : dt('summary.remainingDays', { days })
  }
  return sla.status === 'NotStarted' ? dt('summary.startsAtApproval') : dt('summary.notApplicable')
}

/**
 * The SLA's final result once the recorded results stopped the clock (R6): "Met – 2.5 days" or "Breached – 1.5 days
 * over". Null while the clock runs or for requests without results (R11).
 */
export function slaFinalText(sla: { status: SlaStatus; targetWorkingDays: number; stoppedAt?: string; elapsedDays?: number | null }): string | null {
  if (!sla.stoppedAt || sla.elapsedDays === undefined || sla.elapsedDays === null) {
    return null
  }
  if (sla.status === 'Breached') {
    // Both are already on one decimal; round the difference so 2.3 - 2.0 doesn't read 0.2999.
    const over = Math.max(0, Math.round((sla.elapsedDays - sla.targetWorkingDays) * 10) / 10)
    return dt('summary.breachedDays', { days: formatDays(over) })
  }
  return dt('summary.metDays', { days: formatDays(sla.elapsedDays) })
}

/** "Already decided by Dana Cruz on Dec 28, 2026, 9:30 AM." (medical-request-actions.md, X-17). */
export function alreadyDecided(decided: { by: string | null; at: string }): string {
  return dt('decision.problems.alreadyDecided', { name: decided.by ?? dt('decision.problems.someoneElse'), time: formatMoment(decided.at) })
}
