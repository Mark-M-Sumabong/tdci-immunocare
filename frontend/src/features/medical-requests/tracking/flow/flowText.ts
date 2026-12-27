import type { WorkflowStep, WorkflowStepState } from '../../../../components/navigation/HorizontalWorkflowTracker.tsx'
import { hasText, t } from '../../../../i18n/i18n.ts'
import { formatCount } from '../../../../utils/format.ts'
import { formatDate, formatMoment } from '../../create/format.ts'
import { dt, milestoneLabel } from '../../detail/detailText.ts'
import { eventDetail, eventLabel, onBehalfOfText, performerParts } from '../../detail/tabs/audit/auditText.ts'
import { ownerParts, remarkText, rowName, stepBadge } from '../../detail/tabs/processTracking/processTrackingText.ts'
import type { RequestTracking, TrackingFlowStep, TrackingMatch } from '../types.ts'

/** A text under `medicalRequests.tracking.track.*`. */
export function ft(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.tracking.track.${key}`, options)
}

/** A counted text; the number is shown with its thousands separators. */
export function countedText(key: string, count: number): string {
  return ft(key, { count, formatted: formatCount(count) })
}

/** What screen readers hear for each step's state. */
export const stepStateText = (): Record<WorkflowStepState, string> => ({
  completed: ft('step.completed'),
  current: ft('step.current'),
  upcoming: ft('step.upcoming'),
  stopped: ft('step.stopped'),
})

/** When a step happened, or its plan. Never one shown as the other. */
function stepDetail(at: string | null, plannedOn: string | null): string | undefined {
  return at ? formatMoment(at) : plannedOn ? ft('step.planned', { date: formatDate(plannedOn) }) : undefined
}

/** The search result's steps. */
export function matchSteps(steps: TrackingMatch['steps']): WorkflowStep[] {
  return steps.map((step) => ({ id: step.key, label: step.name, state: step.state, detail: stepDetail(step.at, step.expectedOn) }))
}

const STEP_STATES: Record<TrackingFlowStep['status'], WorkflowStepState> = {
  Completed: 'completed',
  InProgress: 'current',
  Pending: 'upcoming',
  Skipped: 'upcoming',
  Cancelled: 'stopped',
}

/** View Tracking's steps, by the request's own process; by the page frame's milestones when the process couldn't be read. */
export function trackingSteps(view: Pick<RequestTracking, 'steps' | 'frame'>): WorkflowStep[] {
  if (!view.steps) {
    return view.frame.milestones.map((milestone) => ({
      id: milestone.key,
      label: milestoneLabel(milestone.key),
      state: milestone.state,
      detail: stepDetail(milestone.actualAt, milestone.expectedOn),
    }))
  }
  return view.steps.map((step) => ({
    id: step.key,
    label: step.name,
    state: STEP_STATES[step.status],
    detail:
      step.status === 'Skipped'
        ? ft('step.skipped')
        : ([step.since ? ft('step.since', { time: formatMoment(step.since) }) : undefined, stepDetail(step.at, step.plannedOn)].filter(Boolean).join(' · ') || undefined),
  }))
}

/** The Progress card's line for a step: its date once it is over, otherwise how it stands. */
export function stepOutcome(step: TrackingFlowStep): string {
  switch (step.status) {
    case 'Completed':
    case 'Cancelled':
      return step.at ? formatMoment(step.at) : stepBadge(step.status).label
    case 'InProgress':
      return ft('step.inProgress')
    case 'Skipped':
      return ft('step.skipped')
    default:
      return ft('step.pending')
  }
}

/** The one-line description of the status; one this screen doesn't know yet shows only the badge. */
export function statusDescription(key: string): string | null {
  return hasText(`medicalRequests.tracking.track.view.statusText.${key}`) ? ft(`view.statusText.${key}`) : null
}

export type ActivityRow = { id: string; at: string | null; action: string; by: string; remarks: string }

/** The log's rows, newest first as sent: audit rows by the Audit Trail's texts, otherwise Process Tracking's. */
export function activityRows({ events, steps }: RequestTracking['activity']): ActivityRow[] {
  return events
    ? events.map((event) => ({
        id: `event-${event.id}`,
        at: event.occurredAt,
        action: eventLabel(event),
        by: performerParts(event.performedBy).name,
        remarks: [eventDetail(event), onBehalfOfText(event.onBehalfOf)].filter(Boolean).join(' '),
      }))
    : (steps ?? []).map((row, index) => ({
        id: `step-${row.key}-${index}`,
        at: row.at,
        action: ft('view.stepAction', { name: rowName(row), status: stepBadge(row.status).label }),
        by: ownerParts(row.owner).primary,
        remarks: remarkText(row.remark),
      }))
}

/** Step 4's action by name: the header's own, or tracking's; null for one this screen doesn't know yet. */
export function shortcutLabel(code: string): string | null {
  if (hasText(`medicalRequests.tracking.track.view.shortcuts.${code}`)) {
    return ft(`view.shortcuts.${code}`)
  }
  return hasText(`medicalRequests.detail.actions.${code}`) ? dt(`actions.${code}`) : null
}

/** A reminder's name; an unknown one is shown as sent. */
export function reminderLabel(code: string): string {
  return hasText(`medicalRequests.tracking.track.actions.reminder.templates.${code}`) ? ft(`actions.reminder.templates.${code}`) : code
}

/** A recommendation's sentence; null for one this screen doesn't know yet. */
export function recommendationText(key: string): string | null {
  return hasText(`medicalRequests.tracking.track.actions.recommendations.${key}`) ? ft(`actions.recommendations.${key}`) : null
}

/** A link's relation; an unknown one is shown as sent. */
export function relationLabel(relation: string): string {
  return hasText(`medicalRequests.tracking.track.view.relations.${relation}`) ? ft(`view.relations.${relation}`) : relation
}

export function resultsText({ status, releasedAt }: RequestTracking['documents']['results']): string {
  if (status === 'released') {
    return releasedAt ? ft('view.resultText.released', { time: formatMoment(releasedAt) }) : ft('view.resultText.releasedUndated')
  }
  return ft(status === 'none' ? 'view.resultText.none' : 'view.resultText.pending')
}
