import {
  CalendarCheck,
  CalendarClock,
  CalendarDays,
  Check,
  ClipboardCheck,
  FileCheck,
  FilePen,
  Gauge,
  Hourglass,
  ListChecks,
  Pencil,
  RotateCcw,
  Send,
  Ship,
  Stethoscope,
  TriangleAlert,
  Upload,
  UserCheck,
  X,
  XCircle,
} from 'lucide-react'
import { CopyableValue } from '../../../components/feedback/CopyableValue.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { EntitySummaryStrip, InitialsAvatar, type SummaryItem } from '../../../components/layout/EntitySummaryStrip.tsx'
import { HorizontalWorkflowTracker, type WorkflowStep } from '../../../components/navigation/HorizontalWorkflowTracker.tsx'
import { formatDate, formatMoment } from '../create/format.ts'
import { clearanceLabel, clearanceTone, finalStatusOf, finalStatusTone, statusLabel, statusTone } from '../statusConfig.ts'
import { REQUEST_ACTION_ORDER, type RequestAction, type RequestDetail } from '../types/requestDetail.ts'
import { dt, milestoneLabel, remainingText, slaFinalText, slaLabel, slaTone } from './detailText.ts'
import { isFinalized } from './requestFrame.ts'

// The frame of a request: its number and status, the action buttons, the crew summary and the workflow tracker. Shared
// by the detail page and the action pages (medical-request-actions.md, Part 2, Module A3).

export function HeaderMeta({ detail }: { detail: RequestDetail }) {
  return (
    <>
      <CopyableValue
        value={detail.requestNumber}
        copyLabel={dt('copy', { number: detail.requestNumber })}
        copiedLabel={dt('copied')}
        failedLabel={dt('copyFailed')}
      />
      <StatusBadge label={statusLabel(detail.status)} tone={headerStatusTone(detail)} prefix={dt('statusPrefix')} />
      {detail.escalationLevel ? <StatusBadge label={dt('escalated', { level: detail.escalationLevel })} tone="danger" /> : null}
      {/* Only sent to viewers who may see the outcome (R3). */}
      {detail.outcome ? (
        <StatusBadge
          label={clearanceLabel(detail.outcome.clearance)}
          tone={clearanceTone(detail.outcome.clearance)}
          prefix={dt('clearancePrefix')}
        />
      ) : null}
    </>
  )
}

/**
 * The status badge's colour. A finalized request keeps the label "Fit-to-Work / Final" for every viewer; its colour
 * follows the outcome only for viewers who may see it (F1), others get the status's own green.
 */
function headerStatusTone(detail: RequestDetail) {
  const final = detail.status === 'Completed' && detail.outcome ? finalStatusOf(detail.outcome.clearance) : null
  return final ? finalStatusTone(final) : statusTone(detail.status)
}

const ACTION_ICONS: Record<RequestAction, typeof Pencil> = {
  edit: Pencil,
  approve: Check,
  reject: X,
  'confirm-schedule': CalendarCheck,
  'check-in': UserCheck,
  reschedule: CalendarClock,
  'update-progress': ListChecks,
  'record-results': FileCheck,
  'correct-results': FilePen,
  finalize: Send,
  'upload-document': Upload,
  escalate: TriangleAlert,
  cancel: XCircle,
  reopen: RotateCcw,
}

type HeaderActionsProps = {
  actions: readonly RequestAction[]
  /** The action whose page is open: always shown, and highlighted. */
  current?: RequestAction
  onSelect: (action: RequestAction) => void
}

/**
 * The viewer's allowed actions, in a fixed order (section 9.2, A4). Approve, Reject, Confirm Schedule, Check In,
 * Update Progress and Upload Document open their dialogs.
 * Record Results & Clearance, Correct Results and Finalize & Release open their dialogs too.
 * Edit, Reschedule and Escalate open their action pages, and so does Cancel once the request is approved; before that,
 * Cancel opens its dialog (medical-request-actions.md, X-9). Reopen opens its dialog.
 */
export function HeaderActions({ actions, current, onSelect }: HeaderActionsProps) {
  const ordered = REQUEST_ACTION_ORDER.filter((action) => action === current || actions.includes(action))
  return (
    <div className="request-detail__actions" role="group" aria-label={dt('actions.label')}>
      {ordered.map((action) => {
        const Icon = ACTION_ICONS[action]
        return (
          <button
            key={action}
            type="button"
            aria-current={action === current ? 'page' : undefined}
            className={`button${action === current ? ' request-detail__action--current' : action === 'approve' || action === 'confirm-schedule' ? ' button--primary' : action === 'cancel' || action === 'reject' ? ' request-detail__action--danger' : ''}`}
            onClick={() => onSelect(action)}
          >
            <Icon size={16} aria-hidden="true" />
            {dt(`actions.${action}`)}
          </button>
        )
      })}
    </div>
  )
}

type RequestSummaryProps = {
  detail: RequestDetail
  /** False leaves out the SLA and the tracker, where the page shows them in cards of their own (View Tracking). */
  progress?: boolean
  /** Facts after the request's own. */
  extraItems?: readonly SummaryItem[]
}

export function RequestSummary({ detail, progress = true, extraItems = [] }: RequestSummaryProps) {
  const { crew, sla } = detail
  const finalSla = slaFinalText(sla)
  const facts: SummaryItem[] = [
    {
      id: 'service-purpose',
      label: dt('summary.servicePurpose'),
      value: detail.servicePurpose.purpose,
      secondary: detail.servicePurpose.services.length > 0 ? detail.servicePurpose.services.join(', ') : undefined,
      icon: <Stethoscope size={18} />,
    },
    {
      id: 'deployment',
      label: dt('summary.deployment'),
      value: detail.deployment ? detail.deployment.vesselName : dt('summary.noDeployment'),
      secondary: detail.deployment ? dt('summary.joining', { date: formatDate(detail.deployment.joiningDate) }) : undefined,
      icon: <Ship size={18} />,
    },
    {
      id: 'requested-on',
      label: dt('summary.requestedOn'),
      value: detail.requestedAt ? <time dateTime={detail.requestedAt}>{formatMoment(detail.requestedAt)}</time> : dt('summary.notApplicable'),
      icon: <CalendarDays size={18} />,
    },
    {
      id: 'target-completion',
      label: dt('summary.targetCompletion'),
      value: formatDate(detail.targetCompletion.date),
      secondary: dt('summary.workingDays', { count: detail.targetCompletion.workingDays }),
      icon: <ClipboardCheck size={18} />,
    },
  ]
  const slaItems: SummaryItem[] = [
    {
      id: 'sla-status',
      label: dt('summary.slaStatus'),
      value: <StatusBadge label={slaLabel(sla.status)} tone={slaTone(sla.status)} />,
      icon: <Gauge size={18} />,
    },
    // A finalized request: Remaining reads Completed, with the final turnaround under it (F10). Otherwise, once the
    // recorded results stopped the clock (R6), the final result instead of the countdown.
    isFinalized(detail)
      ? {
          id: 'remaining',
          label: dt('summary.remaining'),
          value: dt('summary.completed'),
          secondary: finalSla ?? undefined,
          icon: <Hourglass size={18} />,
        }
      : finalSla
      ? {
          id: 'remaining',
          label: dt('summary.turnaround'),
          value: finalSla,
          secondary: sla.stoppedAt ? dt('summary.stoppedOn', { date: formatMoment(sla.stoppedAt) }) : undefined,
          icon: <Hourglass size={18} />,
        }
      : {
          id: 'remaining',
          label: dt('summary.remaining'),
          value: remainingText(sla),
          secondary: sla.dueDate ? dt('summary.dueOn', { date: formatDate(sla.dueDate) }) : undefined,
          icon: <Hourglass size={18} />,
        },
  ]

  // Results & Clearance once recorded: "Completed – Cleared" with its time, for viewers who may see the outcome (R9).
  const steps: WorkflowStep[] = detail.milestones.map((milestone) => ({
    id: milestone.key,
    label: milestoneLabel(milestone.key),
    state: milestone.state,
    detail: milestone.actualAt ? (
      <>
        {milestone.key === 'fit-to-work' && isFinalized(detail) ? (
          <span className="request-detail__tracker-outcome">{dt('tracker.finalized')}</span>
        ) : null}
        {milestone.key === 'results-clearance' && detail.outcome ? (
          <span className="request-detail__tracker-outcome">
            {dt('tracker.outcome', { clearance: clearanceLabel(detail.outcome.clearance) })}
          </span>
        ) : null}
        <time dateTime={milestone.actualAt}>{formatMoment(milestone.actualAt)}</time>
      </>
    ) : milestone.expectedOn ? (
      dt('tracker.expected', { date: formatDate(milestone.expectedOn) })
    ) : undefined,
  }))

  return (
    <EntitySummaryStrip
      label={dt('summary.label')}
      lead={
        <div className="request-detail__crew">
          {/* TODO(photo): initials until a crew photo store exists (decision 4). */}
          <InitialsAvatar initials={crew.initials} />
          <div className="request-detail__crew-text">
            <p className="request-detail__crew-name">{crew.displayName}</p>
            <p className="request-detail__crew-line">{dt('summary.crewId', { number: crew.employeeNumber })}</p>
            <p className="request-detail__crew-line">{crew.position}</p>
            <p className="request-detail__crew-line request-detail__crew-vessel">
              {crew.vesselName ? <span>{crew.vesselName}</span> : null}
              <StatusBadge label={dt(`summary.employment.${crew.employment}`)} tone={crew.employment === 'Active' ? 'success' : 'neutral'} />
            </p>
          </div>
        </div>
      }
      items={[...facts, ...(progress ? slaItems : []), ...extraItems]}
      footer={!progress ? undefined : (
        <HorizontalWorkflowTracker
          label={dt('tracker.label')}
          steps={steps}
          stateText={{
            completed: dt('tracker.state.completed'),
            current: dt('tracker.state.current'),
            upcoming: dt('tracker.state.upcoming'),
            stopped: dt('tracker.state.stopped'),
          }}
        />
      )}
    />
  )
}
