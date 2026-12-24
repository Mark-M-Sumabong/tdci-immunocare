import type { StatusTone } from '../../../../components/feedback/StatusBadge.tsx'
import type { TimelineState, VerticalTimelineItem } from '../../../../components/feedback/VerticalTimeline.tsx'
import type { CalloutTone } from '../../../../components/feedback/InfoCallout.tsx'
import { hasText, t } from '../../../../i18n/i18n.ts'
import { formatDate, formatMoment } from '../../create/format.ts'
import type { OverviewTimelineItem } from '../../types/requestDetail.ts'
import type { ApprovalStep, ApprovalStepStatus, ChangeRequest, ChangeRequestStatus, ChangeRequestSummary, ImpactCheck, ImpactStatus } from './types.ts'

/** A text under `medicalRequests.actions.*`. */
export function at(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.actions.${key}`, options)
}

const has = (key: string) => hasText(`medicalRequests.actions.${key}`)

// ---- Approval steps ----

const STEP_TONES: Record<ApprovalStepStatus, StatusTone> = {
  Waiting: 'neutral',
  Pending: 'info',
  Approved: 'success',
  Rejected: 'danger',
  Acknowledged: 'success',
  Skipped: 'neutral',
}

/** A step's badge. A pending step past its due time reads Overdue (worked out by the server when read). */
export function stepBadge(step: Pick<ApprovalStep, 'status' | 'overdue'>): { label: string; tone: StatusTone } {
  return step.status === 'Pending' && step.overdue
    ? { label: at('approval.status.Overdue'), tone: 'danger' }
    : { label: at(`approval.status.${step.status}`), tone: STEP_TONES[step.status] }
}

/** When a step was decided or is due: "Dec 28, 2026, 5:00 PM", "Due Dec 28, 2026, 5:00 PM", or a dash. */
export function stepTime(step: Pick<ApprovalStep, 'status' | 'decidedAt' | 'dueAt'>): string {
  if (step.decidedAt) {
    return formatMoment(step.decidedAt)
  }
  return step.status === 'Pending' && step.dueAt ? at('approval.due', { time: formatMoment(step.dueAt) }) : at('none')
}

// ---- Change requests ----

const OPEN: readonly ChangeRequestStatus[] = ['PendingApproval', 'Open', 'InReview']

/** Waiting for a decision (or, for an escalation, for a resolution). */
export function isOpen(status: ChangeRequestStatus): boolean {
  return OPEN.includes(status)
}

/** The change request an action page shows: the open one, else the last finished one. Drafts belong to the form, and a discarded one was never sent. */
export function currentChangeRequest(items: readonly ChangeRequestSummary[]): ChangeRequestSummary | null {
  return items.find((item) => isOpen(item.status)) ?? items.find((item) => item.status !== 'Draft' && !(item.status === 'Withdrawn' && item.submittedAt === null)) ?? null
}

const BANNER_TONES: Record<ChangeRequestStatus, CalloutTone> = {
  Draft: 'info',
  PendingApproval: 'info',
  Applied: 'success',
  Rejected: 'danger',
  Withdrawn: 'info',
  Open: 'warning',
  InReview: 'info',
  Resolved: 'success',
  Closed: 'info',
}

export function bannerTone(status: ChangeRequestStatus): CalloutTone {
  return BANNER_TONES[status]
}

const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/

/** Display values with their ISO dates written out. */
export function displayParams(params: Record<string, string> | undefined): Record<string, string> {
  return Object.fromEntries(Object.entries(params ?? {}).map(([name, value]) => [name, ISO_DATE.test(value) ? formatDate(value) : value]))
}

type NextStep = { heading: string; description: string; tone: 'accent' | 'info' | 'danger' | 'warning' }

/** The Next Action card once a change request is submitted: the viewer's own decision, who it waits for, or how it ended. */
export function nextStep(changeRequest: Pick<ChangeRequest, 'kind' | 'status' | 'approval'> & Partial<Pick<ChangeRequest, 'escalation' | 'allowedActions'>>): NextStep {
  const kind = at(`kinds.${changeRequest.kind}`)
  const text = (key: string, tone: NextStep['tone'], options?: Record<string, unknown>): NextStep => ({
    heading: at(`next.${key}.heading`, { kind, ...options }),
    description: at(`next.${key}.description`, { kind, ...options }),
    tone,
  })
  const { escalation, allowedActions = [] } = changeRequest
  if (escalation && isOpen(changeRequest.status)) {
    const tone = escalation.overdue ? 'warning' : null
    const params = { recipient: escalation.recipient.label, level: escalation.level, due: formatMoment(escalation.dueAt) }
    return allowedActions.includes('acknowledge')
      ? text('yourEscalation', tone ?? 'accent', params)
      : allowedActions.includes('resolve')
        ? text('yourResolution', tone ?? 'accent', params)
        : text(changeRequest.status, tone ?? 'info', params)
  }
  if (changeRequest.status === 'Applied' && (changeRequest.kind === 'Cancellation' || changeRequest.kind === 'Reopen')) {
    return text(changeRequest.kind === 'Cancellation' ? 'cancelled' : 'reopened', 'info')
  }
  if (changeRequest.status !== 'PendingApproval') {
    return text(changeRequest.status, changeRequest.status === 'Rejected' ? 'danger' : 'info')
  }
  const step = changeRequest.approval?.steps.find((candidate) => candidate.status === 'Pending')
  if (!step) {
    return text('PendingApproval', 'info')
  }
  const due = step.dueAt ? formatMoment(step.dueAt) : at('none')
  if (step.canDecide) {
    return text(step.kind === 'Acknowledge' ? 'yourAcknowledgement' : 'yourDecision', step.overdue ? 'warning' : 'accent', { due })
  }
  return text(step.kind === 'Acknowledge' ? 'waitingAcknowledgement' : 'waiting', step.overdue ? 'warning' : 'info', { approver: step.approverLabel, due })
}

// ---- The timeline's sub-event ----

const SUB_EVENT_STATES: Partial<Record<ChangeRequestStatus, TimelineState>> = {
  Applied: 'completed',
  Resolved: 'completed',
  Rejected: 'stopped',
  Withdrawn: 'stopped',
  Closed: 'stopped',
}

/** The change request as a line of the Request Timeline, e.g. "Reschedule Request (In Process)". */
export function subEventItem(changeRequest: Pick<ChangeRequest, 'id' | 'kind' | 'status' | 'submittedAt'>): VerticalTimelineItem {
  return {
    id: `change-request-${changeRequest.id}`,
    label: at('timeline.label', { kind: at(`kinds.${changeRequest.kind}`), status: at(`timeline.status.${changeRequest.status}`) }),
    state: SUB_EVENT_STATES[changeRequest.status] ?? 'current',
    time: changeRequest.submittedAt ? formatMoment(changeRequest.submittedAt) : undefined,
    sub: true,
  }
}

/**
 * The milestone a sub-event sits under: the one in progress when it was submitted, which is the first not reached by
 * then. Null after the last. The same rule as the Process Tracking rows' `parentKey`.
 */
export function subEventParent(timeline: readonly Pick<OverviewTimelineItem, 'key' | 'at'>[], submittedAt: string): OverviewTimelineItem['key'] | null {
  const submitted = Date.parse(submittedAt)
  return timeline.find((item) => item.at === null || Date.parse(item.at) > submitted)?.key ?? null
}

// ---- Impact check ----

const IMPACT_ORDER: Record<ImpactStatus, number> = { fail: 0, warn: 1, pass: 2 }

/** A check's message; a rule this screen doesn't know still shows how it came out, so a failure is never hidden. */
export function impactText(check: ImpactCheck): string {
  const params = displayParams(check.params)
  const key = `impact.checks.${check.key}.${check.status}`
  const why = params.reason ? `${key}-${params.reason}` : key
  return has(why) ? at(why, params) : has(key) ? at(key, params) : at(`impact.unknown.${check.status}`)
}

/** Problems first, then warnings, then what passed; the server's order within each. */
export function sortImpact(checks: readonly ImpactCheck[]): ImpactCheck[] {
  return [...checks].sort((a, b) => IMPACT_ORDER[a.status] - IMPACT_ORDER[b.status])
}

/** A failed check blocks submitting; a warning doesn't. */
export function impactBlocks(checks: readonly ImpactCheck[]): boolean {
  return checks.some((check) => check.status === 'fail')
}

/** "1 problem, 2 warnings", or "All checks passed". */
export function impactSummary(checks: readonly ImpactCheck[]): string {
  const count = (status: ImpactStatus) => checks.filter((check) => check.status === status).length
  const parts = [
    count('fail') > 0 ? at('impact.problems', { count: count('fail') }) : null,
    count('warn') > 0 ? at('impact.warnings', { count: count('warn') }) : null,
  ].filter((part): part is string => part !== null)
  return parts.length > 0 ? parts.join(', ') : at('impact.allPassed')
}
