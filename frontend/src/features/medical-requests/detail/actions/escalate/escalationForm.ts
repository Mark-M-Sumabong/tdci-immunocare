import type { StatusTone } from '../../../../../components/feedback/StatusBadge.tsx'
import type { VerticalTimelineItem } from '../../../../../components/feedback/VerticalTimeline.tsx'
import { hasText } from '../../../../../i18n/i18n.ts'
import { formatMoment } from '../../../create/format.ts'
import type { DetailMilestone } from '../../../types/requestDetail.ts'
import { milestoneLabel } from '../../detailText.ts'
import { at, displayParams, isOpen } from '../actionText.ts'
import type {
  ChangeRequest,
  Escalation,
  EscalationImpact,
  EscalationLevel,
  EscalationPayload,
  EscalationPerson,
  EscalationPriority,
  EscalationRisk,
} from '../types.ts'

// The Escalate form's values and rules, and how a submitted escalation reads (medical-request-actions.md, Part 2,
// decisions 10 to 12). Pure. Levels, people, deadlines and the impact all come from the server.

/** `level` null: the matrix has no level. */
export type EscalationFormState = { level: number | null; priority: EscalationPriority; reasonCode: string; reasonText: string }

export type EscalationErrors = Partial<Record<'level' | 'priority' | 'reasonCode' | 'reasonText', string>>

export const PRIORITIES: readonly EscalationPriority[] = ['Normal', 'High', 'Critical']

export const SUMMARY_MAX = 500

export const PRIORITY_TONES: Record<EscalationPriority, StatusTone> = { Normal: 'info', High: 'warning', Critical: 'danger' }

/** The draft's values, or an empty form at the lowest level that reaches someone. */
export function initialForm(
  draft: Pick<ChangeRequest, 'payload' | 'reasonCode' | 'reasonText'> | null,
  levels: readonly Pick<EscalationLevel, 'level' | 'canReceive'>[],
): EscalationFormState {
  const stored = (draft?.payload ?? {}) as Record<string, unknown>
  const first = levels.find((level) => level.canReceive) ?? levels[0]
  return {
    level: levels.find((level) => level.level === stored.level)?.level ?? first?.level ?? null,
    priority: PRIORITIES.find((priority) => priority === stored.priority) ?? 'Normal',
    reasonCode: draft?.reasonCode ?? '',
    reasonText: draft?.reasonText ?? '',
  }
}

export function sameForm(a: EscalationFormState, b: EscalationFormState): boolean {
  return a.level === b.level && a.priority === b.priority && a.reasonCode === b.reasonCode && a.reasonText.trim() === b.reasonText.trim()
}

/** Null without a level: there is nothing to save then. */
export function payloadOf(form: EscalationFormState): EscalationPayload | null {
  return form.level === null ? null : { level: form.level, priority: form.priority }
}

/** What must be filled in before submitting. A draft may stay incomplete. */
export function validateForm(form: EscalationFormState, levels: readonly EscalationLevel[]): EscalationErrors {
  const errors: EscalationErrors = {}
  const level = levels.find((candidate) => candidate.level === form.level)
  if (!level) {
    errors.level = at('escalate.problems.level')
  } else if (!level.canReceive) {
    errors.level = at('escalate.problems.noRecipients')
  }
  if (form.reasonCode === '') {
    errors.reasonCode = at('escalate.problems.reason')
  }
  if (form.reasonText.trim() === '') {
    errors.reasonText = at('escalate.problems.summary')
  }
  return errors
}

export function levelName(level: number, recipient: string): string {
  return at('escalate.levelName', { level, recipient })
}

// ---- Impact ----

/** "2.5 working days late (50% of the 5-day target)", "On time", or that nothing can be projected. */
export function delayText({ delayDays, delayPercent, slaTargetWorkingDays }: EscalationImpact): string {
  return delayDays === null
    ? at('escalate.impact.unknown')
    : delayDays <= 0
      ? at('escalate.impact.onTime')
      : at('escalate.impact.late', { count: delayDays, percent: delayPercent ?? 0, target: slaTargetWorkingDays })
}

/** A risk's text; one this screen doesn't know still shows, so it is never hidden. */
export function riskText({ key, params }: EscalationRisk): string {
  const values = displayParams(params)
  const path = `escalate.risks.${key}${key === 'deployment-delay' && !values.vessel ? '-no-vessel' : ''}`
  return hasText(`medicalRequests.actions.${path}`) ? at(path, values) : at('escalate.risks.unknown')
}

// ---- People ----

/** Whether someone has been told, or has acknowledged it at this level. */
export function personState(person: EscalationPerson): { label: string; tone: StatusTone; time: string | null } {
  return person.acknowledgedAt
    ? { label: at('escalate.people.acknowledged'), tone: 'success', time: formatMoment(person.acknowledgedAt) }
    : person.notifiedAt
      ? { label: at('escalate.people.notified'), tone: 'info', time: formatMoment(person.notifiedAt) }
      : { label: at('escalate.people.notNotified'), tone: 'neutral', time: null }
}

// ---- The workflow ----

type EscalationProgress = Pick<ChangeRequest, 'status' | 'submittedAt' | 'finishedAt'> & { escalation?: Pick<Escalation, 'level' | 'recipient' | 'assignedAt' | 'events'> | null }

/**
 * Request approved, clinic scheduled, Escalation, Review & Action, Resolution / Closure. The first two are the
 * request's own milestones. Moving up a level goes back to Escalation until the new recipient acknowledges.
 */
export function workflowItems(milestones: readonly DetailMilestone[], change: EscalationProgress | null): VerticalTimelineItem[] {
  const text = (key: string, options?: Record<string, unknown>) => at(`escalate.workflow.${key}`, options)
  const request = (['approved', 'clinic-scheduled'] as const).map((key): VerticalTimelineItem => {
    const milestone = milestones.find((candidate) => candidate.key === key)
    // Only the escalation's own step is the current one here.
    const state = milestone?.state === 'completed' || milestone?.state === 'stopped' ? milestone.state : 'upcoming'
    return { id: key, label: milestoneLabel(key), state, time: milestone?.actualAt ? formatMoment(milestone.actualAt) : undefined }
  })
  const escalation = change?.escalation
  if (!change || !escalation) {
    return [
      ...request,
      { id: 'escalation', label: text('escalation'), state: 'current', description: text('notSubmitted') },
      { id: 'review', label: text('review'), state: 'upcoming' },
      { id: 'resolution', label: text('resolution'), state: 'upcoming' },
    ]
  }
  const { status } = change
  const open = isOpen(status)
  const acknowledged = escalation.events.findLast((event) => event.kind === 'Acknowledged' && event.level === escalation.level)
  const reviewed = acknowledged !== undefined || status === 'Resolved'
  return [
    ...request,
    {
      id: 'escalation',
      label: status === 'Open' ? text('inProcess') : text('escalation'),
      state: status === 'Open' ? 'current' : 'completed',
      description: levelName(escalation.level, escalation.recipient.label),
      time: formatMoment(escalation.assignedAt),
    },
    {
      id: 'review',
      label: text('review'),
      state: status === 'InReview' ? 'current' : reviewed ? 'completed' : 'upcoming',
      description: acknowledged?.byName ? text('acknowledgedBy', { name: acknowledged.byName }) : undefined,
      time: acknowledged ? formatMoment(acknowledged.at) : undefined,
    },
    {
      id: 'resolution',
      label: text('resolution'),
      state: open ? 'upcoming' : status === 'Resolved' ? 'completed' : 'stopped',
      description: open ? undefined : at(`timeline.status.${status}`),
      time: !open && change.finishedAt ? formatMoment(change.finishedAt) : undefined,
    },
  ]
}
