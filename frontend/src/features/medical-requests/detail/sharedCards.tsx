import { CalendarCheck, Check, FileBadge, FileCheck, FilePlus, ListChecks, Route, Send, Sparkles, UserCheck, X } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { VerticalTimeline, type TimelineState, type VerticalTimelineItem } from '../../../components/feedback/VerticalTimeline.tsx'
import { ActionCard } from '../../../components/layout/ActionCard.tsx'
import { formatDate, formatMoment, formatTime } from '../create/format.ts'
import { readinessLabel, readinessTone } from '../statusConfig.ts'
import type { ClearanceReadiness, NextAction, OverviewTimelineItem, OverviewTimelineState, RequestAction } from '../types/requestDetail.ts'
import { approverText, dt, milestoneLabel } from './detailText.ts'

// Cards shared by the Overview and the Request Details tab (medical-request-details-tab.md, Q9): the same data, shown
// the same way.

export function Moment({ at }: { at: string | null }) {
  return at ? <time dateTime={at}>{formatMoment(at)}</time> : null
}

const TIMELINE_STATES: Record<OverviewTimelineState, TimelineState> = {
  completed: 'completed',
  next: 'current',
  'after-approval': 'upcoming',
  pending: 'upcoming',
  stopped: 'stopped',
}

type TimelineCardProps = {
  timeline: OverviewTimelineItem[]
  /** A change request shown under the milestone `after`, or at the end when null (medical-request-actions.md, Part 2). */
  subEvent?: { item: VerticalTimelineItem; after: OverviewTimelineItem['key'] | null }
}

export function TimelineCard({ timeline, subEvent }: TimelineCardProps) {
  const milestones: VerticalTimelineItem[] = timeline.map((item) => ({
    id: item.key,
    label: milestoneLabel(item.key),
    state: TIMELINE_STATES[item.state],
    description: [dt(`overview.timeline.state.${item.state}`), item.by ? dt('overview.timeline.by', { name: item.by }) : null]
      .filter(Boolean)
      .join(' · '),
    time: item.at ? (
      <Moment at={item.at} />
    ) : item.expectedOn ? (
      dt('overview.timeline.expected', { date: formatDate(item.expectedOn) })
    ) : undefined,
  }))
  const items = subEvent
    ? subEvent.after === null
      ? [...milestones, subEvent.item]
      : milestones.flatMap((item) => (item.id === subEvent.after ? [item, subEvent.item] : [item]))
    : milestones
  return (
    <Panel title={dt('overview.timeline.title')} icon={<Route size={18} aria-hidden="true" />}>
      {/* The state is written out in each item's description, so no extra screen-reader state text is needed. */}
      <VerticalTimeline items={items} label={dt('overview.timeline.title')} stateText={{ completed: '', current: '', upcoming: '' }} />
    </Panel>
  )
}

type NextActionCardProps = {
  nextAction: NextAction
  /** The viewer's allowed actions (from the frame); the card repeats some of them. */
  actions: RequestAction[]
  onAction: (action: RequestAction) => void
  /** Opens Create Medical Request, for a follow-up (R12); left out where the wizard can't be opened. */
  onCreateRequest?: () => void
  /** Starts a deployment clearance, once the crew member is medically cleared (crew-medical-records.md, E7). */
  onCreateClearance?: () => void
}

/**
 * What happens next. An approver who may decide gets Approve and Reject here (A6), and someone who may schedule gets
 * Confirm Schedule (S12), as in the page header.
 */
export function NextActionCard({ nextAction, actions, onAction, onCreateRequest, onCreateClearance }: NextActionCardProps) {
  const { key, params } = nextAction
  const item = (part: 'heading' | 'description' | 'link', options?: Record<string, unknown>) => dt(`overview.nextAction.items.${key}.${part}`, options)
  const scheduled = params.appointmentDate && params.clinicName ? { date: formatDate(params.appointmentDate), clinic: params.clinicName } : null
  const team = params.receivingTeam ?? ''
  const description =
    key === 'onboarding-deployment' || key === 'onboarding-with-restrictions' || key === 'replacement-required' || key === 'request-completed'
      ? item('description', { team })
      : key === 'clearance-expired'
        ? item('description', { date: params.validUntil ? formatDate(params.validUntil) : '' })
        : key === 'examination-in-progress'
      ? item('description', { done: params.done ?? 0, total: params.total ?? 0, clinic: params.clinicName ?? '' })
      : key === 'awaiting-clinician-evaluation'
        ? item('description')
        : key === 'proceed-to-examination' && scheduled
      ? item('description', { ...scheduled, purpose: params.purpose ?? '', time: params.startTime ? formatTime(params.startTime) : '' })
      : key === 'examination-scheduled' || key === 'awaiting-clinic-scheduling' || key === 'proceed-to-examination'
        ? scheduled
          ? item('description', scheduled)
          : dt('overview.nextAction.scheduleUnknown')
        : item('description', { approvers: approverText(params.approverRoles) })
  const tone =
    key === 'request-rejected' || key === 'not-cleared' || key === 'replacement-required'
      ? 'danger'
      : key === 'clearance-expired' || key === 'onboarding-with-restrictions'
        ? 'warning'
        : key === 'request-cancelled' || key === 'none' || key === 'results-released' || key === 'request-completed'
          ? 'info'
          : 'accent'
  // The final Next Action shows the readiness it stands for (F11), never more than the key already says.
  const readiness = FINAL_READINESS[key]
  // Confirm Schedule only while waiting on the clinic; Update Progress only while tests are open (M8); Record Results
  // once they are all finished (R10). The header keeps offering Update Progress afterwards, for corrections.
  const shown = NEXT_ACTION_BUTTONS.filter(
    (action) =>
      actions.includes(action) &&
      (action !== 'confirm-schedule' || key === 'awaiting-clinic-scheduling') &&
      (action !== 'update-progress' || key === 'examination-in-progress') &&
      (action !== 'record-results' || key === 'awaiting-clinician-evaluation') &&
      (action !== 'finalize' || FINALIZE_KEYS.includes(key)),
  )
  // Pending Further Evaluation: a follow-up request is made in the wizard, by whoever can create one (R12).
  // TODO(follow-up-prefill): the wizard only opens drafts, so it starts empty rather than as a Follow-up.
  // Clearance expired: a new request, also through the wizard (F11).
  const followUp =
    (key === 'further-evaluation-required' || key === 'clearance-expired') && nextAction.yourTurn && onCreateRequest ? (
      <button type="button" className="button button--primary print-hidden" onClick={onCreateRequest}>
        <FilePlus size={16} aria-hidden="true" />
        {item('link')}
      </button>
    ) : null
  // Beside the handoff, never in its place.
  const clearance =
    (key === 'onboarding-deployment' || key === 'onboarding-with-restrictions') && onCreateClearance ? (
      <button type="button" className="button print-hidden" onClick={onCreateClearance}>
        <FileBadge size={16} aria-hidden="true" />
        {dt('overview.nextAction.createClearance')}
      </button>
    ) : null

  return (
    <ActionCard
      title={dt('overview.nextAction.title')}
      titleIcon={<Sparkles size={18} aria-hidden="true" />}
      heading={item('heading')}
      description={
        <>
          {readiness ? <StatusBadge label={readinessLabel(readiness)} tone={readinessTone(readiness)} /> : null}
          <p>{description}</p>
        </>
      }
      tone={tone}
      actions={
        shown.length > 0 || followUp || clearance ? (
          <>
            {followUp}
            {clearance}
            {shown.map((action) => {
              const Icon = NEXT_ACTION_ICONS[action] ?? CalendarCheck
              return (
                <button
                  key={action}
                  type="button"
                  className={`button${action === 'reject' ? ' request-detail__action--danger' : ' button--primary'}`}
                  onClick={() => onAction(action)}
                >
                  <Icon size={16} aria-hidden="true" />
                  {dt(`actions.${action}`)}
                </button>
              )
            })}
          </>
        ) : undefined
      }
    />
  )
}

/** The actions the Next Action card repeats from the header, in this order. */
const NEXT_ACTION_BUTTONS: readonly RequestAction[] = ['approve', 'reject', 'confirm-schedule', 'check-in', 'update-progress', 'record-results', 'finalize']

/** The Results & Clearance keys after which the finalizer acts (F11). */
const FINALIZE_KEYS: readonly NextAction['key'][] = ['proceed-to-fit-to-work', 'review-restrictions', 'not-cleared']

/** The readiness badge of each final key (F11). */
const FINAL_READINESS: Partial<Record<NextAction['key'], ClearanceReadiness>> = {
  'onboarding-deployment': 'ready-for-onboarding',
  'onboarding-with-restrictions': 'ready-with-restrictions',
  'replacement-required': 'not-ready',
  'clearance-expired': 'expired',
}

const NEXT_ACTION_ICONS: Partial<Record<RequestAction, typeof Check>> = {
  approve: Check,
  reject: X,
  'confirm-schedule': CalendarCheck,
  'check-in': UserCheck,
  'update-progress': ListChecks,
  'record-results': FileCheck,
  finalize: Send,
}
