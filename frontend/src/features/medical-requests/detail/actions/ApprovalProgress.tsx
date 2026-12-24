import { useState } from 'react'
import { Check, ClipboardCheck, ListChecks, X } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { DataTable, type DataColumn } from '../../../../components/data/DataTable.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { StepDecisionDialog } from './StepDecisionDialog.tsx'
import { at, stepBadge, stepTime } from './actionText.ts'
import type { ChangeRequestService } from './changeRequestService.ts'
import type { ApprovalProgressData, ApprovalStep, ChangeReason, StepDecision } from './types.ts'

type ApprovalProgressProps = {
  /** The page's own title for it; "Approval Progress" by default. */
  title?: string
  approval: ApprovalProgressData
  /** The rejection reasons: names for a rejected step, choices for Reject. Null while loading or when they failed. */
  reasons: readonly ChangeReason[] | null
  /** Why the reasons couldn't be loaded; Reject stays disabled without them. */
  reasonsError?: string | null
  service: ChangeRequestService
  onDecided: (decision: StepDecision) => void
  onChanged: () => void
}

const columns = (reasons: readonly ChangeReason[] | null): DataColumn<ApprovalStep>[] => [
  { id: 'level', header: at('approval.columns.level'), cell: (step) => step.level },
  {
    id: 'approver',
    header: at('approval.columns.approver'),
    primary: true,
    cell: (step) => (
      <span className="approval-progress__approver">
        <strong>{step.approverLabel}</strong>
        {step.kind === 'Acknowledge' ? <span className="approval-progress__detail">{at('approval.acknowledges')}</span> : null}
      </span>
    ),
  },
  {
    id: 'status',
    header: at('approval.columns.status'),
    cell: (step) => {
      const badge = stepBadge(step)
      const reason = step.reasonCode ? (reasons?.find((candidate) => candidate.code === step.reasonCode)?.name ?? null) : null
      return (
        <span className="approval-progress__approver">
          <StatusBadge label={badge.label} tone={badge.tone} />
          {reason ? <span className="approval-progress__detail">{at('approval.reason', { reason })}</span> : null}
          {step.source ? <span className="approval-progress__detail">{at(`approval.confirmedBy.${step.source}`)}</span> : null}
          {step.note ? <span className="approval-progress__detail approval-progress__note">{at('approval.note', { note: step.note })}</span> : null}
        </span>
      )
    },
  },
  { id: 'by', header: at('approval.columns.by'), cell: (step) => step.decidedByName ?? at('none') },
  { id: 'at', header: at('approval.columns.at'), cell: stepTime },
]

/**
 * The approval's steps in order: who decides, where each stands (Overdue once past its due time), and when. The
 * viewer's own step gets its buttons: Approve and Reject, or Acknowledge and Reject for the clinic's confirmation. The
 * server says whose step it is (`canDecide`) and checks it again.
 */
export function ApprovalProgress({ title = at('approval.title'), approval, reasons, reasonsError, service, onDecided, onChanged }: ApprovalProgressProps) {
  const [deciding, setDeciding] = useState<{ decision: StepDecision; step: ApprovalStep } | null>(null)
  const mine = approval.steps.find((step) => step.canDecide)
  return (
    <Panel title={title} icon={<ListChecks size={18} aria-hidden="true" />}>
      <DataTable rows={approval.steps} columns={columns(reasons)} rowKey={(step) => step.level} caption={at('approval.caption')} />
      {mine ? (
        <div className="approval-progress__decide print-hidden" role="group" aria-label={at('approval.actions')}>
          <p>{at('approval.yourStep', { level: mine.level })}</p>
          <button
            type="button"
            className="button button--primary"
            onClick={() => setDeciding({ decision: mine.kind === 'Acknowledge' ? 'acknowledge' : 'approve', step: mine })}
          >
            {mine.kind === 'Acknowledge' ? <ClipboardCheck size={16} aria-hidden="true" /> : <Check size={16} aria-hidden="true" />}
            {at(mine.kind === 'Acknowledge' ? 'approval.acknowledge' : 'approval.approve')}
          </button>
          <button
            type="button"
            className="button request-detail__action--danger"
            disabled={reasons === null}
            onClick={() => setDeciding({ decision: 'reject', step: mine })}
          >
            <X size={16} aria-hidden="true" />
            {at('approval.reject')}
          </button>
          {reasonsError ? <p role="alert">{at('approval.reasonsFailed', { message: reasonsError })}</p> : null}
        </div>
      ) : null}
      {deciding ? (
        <StepDecisionDialog
          decision={deciding.decision}
          approval={approval}
          step={deciding.step}
          reasons={reasons ?? []}
          service={service}
          onClose={() => setDeciding(null)}
          onDecided={(decision) => {
            setDeciding(null)
            onDecided(decision)
          }}
          onChanged={onChanged}
        />
      ) : null}
    </Panel>
  )
}
