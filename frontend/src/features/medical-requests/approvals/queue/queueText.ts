import type { KpiTrend } from '../../../../components/data/KpiTile.tsx'
import type { StatusTone } from '../../../../components/feedback/StatusBadge.tsx'
import type { VerticalTimelineItem } from '../../../../components/feedback/VerticalTimeline.tsx'
import type { ChecklistStatus, StatusChecklistItem } from '../../../../components/StatusChecklist.tsx'
import { hasText, t } from '../../../../i18n/i18n.ts'
import { formatCount } from '../../../../utils/format.ts'
import { formatDate, formatMoment, formatTime } from '../../create/format.ts'
import { ownerParts } from '../../detail/tabs/processTracking/processTrackingText.ts'
import type { ProcessStepStatus, ProcessTrackingRow } from '../../detail/tabs/processTracking/types.ts'
import type {
  ApprovalCheck,
  ApprovalCheckState,
  ApprovalInfo,
  ApprovalItem,
  ApprovalItemStatus,
  ApprovalSuggestion,
  ApprovalTimeLeft,
  BulkAction,
  BulkItemResult,
} from '../types.ts'

/** A text under `medicalRequests.approvals.queue.*`. */
export function qt(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.approvals.queue.${key}`, options)
}

const has = (key: string) => hasText(`medicalRequests.approvals.queue.${key}`)

/** A counted text; the number is shown with its thousands separators. */
export function counted(key: string, count: number, options?: Record<string, unknown>): string {
  return qt(key, { ...options, count, formatted: formatCount(count) })
}

// ---- Status ----

const STATUS_TONES: Record<ApprovalItemStatus, StatusTone> = {
  Pending: 'warning',
  ClarificationRequested: 'info',
  Revised: 'info',
  Approved: 'success',
  Rejected: 'danger',
  Cancelled: 'neutral',
}

export function statusBadge(status: ApprovalItemStatus): { label: string; tone: StatusTone } {
  return { label: qt(`status.${status}`), tone: STATUS_TONES[status] }
}

// ---- Time ----

/** Working minutes in their two largest units: "1d 4h", "4h", "2h 30m", "45m". A day is as long as `perDay` says. */
export function durationText(minutes: number, perDay: number): string {
  const days = Math.floor(minutes / perDay)
  const rest = minutes % perDay
  const hours = Math.floor(rest / 60)
  const left = rest % 60
  const parts = [
    ...(days > 0 ? [qt('time.days', { days: formatCount(days) })] : []),
    ...(hours > 0 ? [qt('time.hours', { hours })] : []),
    ...(days === 0 && left > 0 ? [qt('time.minutes', { minutes: left })] : []),
  ]
  return parts.length > 0 ? parts.join(' ') : qt('time.underMinute')
}

/** "4h left", "Overdue by 2h", or "Paused" while a clarification waits. */
export function timeText(time: ApprovalTimeLeft): string {
  if (time.overdue) {
    return qt('time.overdue', { time: durationText(time.minutes, time.minutesPerDay) })
  }
  return time.paused ? qt('time.paused') : qt('time.left', { time: durationText(time.minutes, time.minutesPerDay) })
}

/** Now against before, as a tile's trend; null without anything to compare. `duration` compares two lengths of time in minutes. */
export function trendOf(now: number | null, before: number | null, period: string, duration?: { minutesPerDay: number }): KpiTrend | undefined {
  if (now === null || before === null) {
    return undefined
  }
  const change = now - before
  const named = { period: qt(`tiles.periods.${period}`) }
  if (change === 0) {
    return { direction: 'flat', text: qt('tiles.same', named), spoken: qt('tiles.flat') }
  }
  const direction = change > 0 ? 'up' : 'down'
  const size = Math.abs(change)
  return {
    direction,
    spoken: qt(`tiles.${direction}`),
    text: duration
      ? qt(change > 0 ? 'tiles.longer' : 'tiles.shorter', { ...named, amount: durationText(size, duration.minutesPerDay) })
      : qt(change > 0 ? 'tiles.more' : 'tiles.fewer', { ...named, amount: formatCount(size) }),
  }
}

// ---- The preview ----

const ROW_STATES: Record<ProcessStepStatus, VerticalTimelineItem['state']> = {
  Completed: 'completed',
  InProgress: 'current',
  Pending: 'upcoming',
  Skipped: 'upcoming',
  // The decision above already shows where the request ended.
  Cancelled: 'upcoming',
}

/** What follows an approval, in the workflow's order. */
const LATER_STEPS = ['clinic-scheduled', 'medical-examination', 'results-clearance', 'fit-to-work'] as const

/**
 * The Approval Flow: the approval in its three parts, between the request's creation and its later steps, which are
 * Process Tracking's own. The preview sends only the steps with a time; the others haven't started.
 */
export function approvalFlow(info: ApprovalInfo, rows: readonly ProcessTrackingRow[]): VerticalTimelineItem[] {
  const steps = rows.filter((row) => row.kind === 'step')
  const created = steps.find((row) => row.key === 'created')
  const { status, decidedAt, decidedByName } = info
  const pending = status === 'Pending' || status === 'ClarificationRequested' || status === 'Revised'
  const decided = decidedAt ? formatMoment(decidedAt) : undefined
  const by = decidedAt ? qt('flow.by', { name: decidedByName ?? qt('table.someone') }) : undefined
  const waiting = status === 'ClarificationRequested' ? qt('flow.waitingAnswer') : status === 'Revised' ? qt('flow.revised') : undefined
  return [
    ...(created ? [{ id: 'created', label: created.name, state: 'completed' as const, time: created.at ? formatMoment(created.at) : undefined }] : []),
    { id: 'submitted', label: qt('flow.submitted'), state: 'completed', time: info.submittedAt ? formatMoment(info.submittedAt) : undefined },
    {
      id: 'review',
      label: qt('flow.review'),
      state: pending ? 'current' : status === 'Cancelled' ? 'stopped' : 'completed',
      description: pending ? [waiting, info.time ? timeText(info.time) : undefined].filter(Boolean).join(' · ') || undefined : status === 'Cancelled' ? qt('flow.cancelled') : undefined,
    },
    status === 'Approved'
      ? { id: 'decision', label: qt('flow.approved'), state: 'completed', description: by, time: decided }
      : status === 'Rejected'
        ? { id: 'decision', label: qt('flow.rejected'), state: 'stopped', description: by, time: decided }
        : { id: 'decision', label: qt('flow.decision'), state: 'upcoming' },
    ...LATER_STEPS.map((key): VerticalTimelineItem => {
      const row = steps.find((step) => step.key === key)
      // One name per step, whether it was sent or not.
      const label = qt(`flow.steps.${key}`)
      return row
        ? {
            id: key,
            label,
            state: ROW_STATES[row.status],
            description: row.status === 'InProgress' ? ownerParts(row.owner).primary : undefined,
            time: row.status === 'Completed' && row.at ? formatMoment(row.at) : undefined,
          }
        : { id: key, label, state: 'upcoming' }
    }),
  ]
}

const CHECK_STATUS: Record<ApprovalCheckState, ChecklistStatus> = { Pass: 'passed', Warning: 'warning', Fail: 'failed', NotApplicable: 'pending' }

export function checkLabel(key: string): string {
  return has(`summary.checks.${key}`) ? qt(`summary.checks.${key}`) : key
}

/** Why a check came out as it did, with its dates, names and coverage written out. */
export function checkDetail(check: Pick<ApprovalCheck, 'reason' | 'params'>): string {
  const key = `summary.reasons.${check.reason}`
  if (!has(key)) {
    return qt('summary.reasons.unknown')
  }
  const params: Record<string, string> = { ...check.params }
  for (const name of ['last', 'validUntil', 'date']) {
    if (params[name]) params[name] = formatDate(params[name])
  }
  if (params.time) params.time = formatTime(params.time)
  if (params.missing) {
    params.missing = params.missing
      .split(',')
      .map((part) => (has(`summary.missing.${part}`) ? qt(`summary.missing.${part}`) : part))
      .join(', ')
  }
  if (params.type) {
    params.coverage = qt('summary.coverage', { type: t(`medicalRequests.create.serviceCoverage.coverage.${params.type}.label`), percent: params.percent ?? '0' })
  }
  if (check.reason === 'duplicate-request') {
    const hidden = Number(params.hidden ?? 0)
    params.open = [params.requests, hidden > 0 ? qt('summary.hidden', { count: hidden }) : undefined].filter(Boolean).join(', ')
    if (params.reason) params.context = 'reason'
  }
  return qt(key, params)
}

export function checklistItems(checks: readonly ApprovalCheck[]): StatusChecklistItem[] {
  return checks.map((check) => ({ id: check.key, label: checkLabel(check.key), status: CHECK_STATUS[check.state], detail: checkDetail(check) }))
}

const DECISION_TONES: Record<ApprovalSuggestion['decision'], StatusTone> = { Approve: 'success', Review: 'warning', Reject: 'danger' }
const RISK_TONES: Record<ApprovalSuggestion['risk'], StatusTone> = { Low: 'success', Medium: 'warning', High: 'danger' }

export function suggestionBadges(suggestion: ApprovalSuggestion): { label: string; tone: StatusTone }[] {
  return [
    { label: qt('insight.suggested', { decision: qt(`insight.decisions.${suggestion.decision}`) }), tone: DECISION_TONES[suggestion.decision] },
    { label: qt('insight.risk', { risk: qt(`insight.risks.${suggestion.risk}`) }), tone: RISK_TONES[suggestion.risk] },
  ]
}

// ---- Bulk results ----

export function resultBadge(result: BulkItemResult, action: BulkAction): { label: string; tone: StatusTone } {
  switch (result.outcome) {
    case 'Decided':
      return action === 'approve' ? { label: qt('results.outcomes.approved'), tone: 'success' } : { label: qt('results.outcomes.rejected'), tone: 'danger' }
    case 'Skipped':
      return { label: qt('results.outcomes.Skipped'), tone: 'warning' }
    default:
      return { label: qt('results.outcomes.Failed'), tone: 'danger' }
  }
}

/** Why an item wasn't decided; null for one that was. */
export function resultReason(result: BulkItemResult): string | null {
  if (result.outcome === 'Decided') {
    return null
  }
  const key = `results.codes.${result.code ?? 'other'}`
  return qt(has(key) ? key : 'results.codes.other', { name: result.decidedBy ?? qt('table.someone') })
}

/** What kind of approval an item is; null for a new request, which needs no name. */
export function kindLabel(item: Pick<ApprovalItem, 'kind'>): string | null {
  return item.kind === 'NewRequest' ? null : t(`medicalRequests.actions.kinds.${item.kind}`)
}
