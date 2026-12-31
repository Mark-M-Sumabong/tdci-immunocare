import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { VerticalTimeline, type VerticalTimelineItem } from '../../../../components/feedback/VerticalTimeline.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { StatusChecklist } from '../../../../components/StatusChecklist.tsx'
import { formatMoment } from '../../../medical-requests/create/format.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { rt } from '../../hub/recordsText.ts'
import { clearanceChecks } from './clearanceChecks.ts'
import { clt, officerText } from './clearanceText.ts'
import { ReadinessResult } from './ReviewReadinessStep.tsx'
import type { Clearance } from './types.ts'

function progress(clearance: Clearance): VerticalTimelineItem[] {
  const { approval, submittedAt, status } = clearance
  const decided = approval?.decision ?? null
  return [
    { id: 'created', label: clt('approve.created', { name: clearance.createdByName ?? rt('none') }), state: 'completed', time: formatMoment(clearance.createdAt) },
    {
      id: 'submitted',
      label: clt('approve.submitted'),
      state: submittedAt ? 'completed' : 'current',
      time: submittedAt ? formatMoment(submittedAt) : undefined,
    },
    {
      id: 'decision',
      label: clt('approve.decision', { name: officerText(approval?.officerName, approval?.officerTitle) }),
      state: decided === 'rejected' ? 'stopped' : decided ? 'completed' : submittedAt ? 'current' : 'upcoming',
      description:
        decided === 'approved'
          ? clt('approve.approved')
          : decided === 'rejected'
            ? clt('approve.rejected', { reason: approval?.reasonName ?? rt('none') })
            : approval?.dueAt
              ? clt(approval.overdue ? 'approve.overdue' : 'approve.decisionPending', { date: formatMoment(approval.dueAt) })
              : clt('approve.waiting'),
      time: approval?.decidedAt ? formatMoment(approval.decidedAt) : undefined,
    },
    { id: 'issued', label: clt('approve.issue'), state: clearance.issuedAt ? 'completed' : status === 'approved' ? 'current' : 'upcoming', time: clearance.issuedAt ? formatMoment(clearance.issuedAt) : undefined },
  ]
}

/** Who prepared it, who decides and what came of it. */
export function ApprovalProgress({ clearance }: { clearance: Clearance }) {
  return (
    <Panel title={clt('approve.progress')}>
      <VerticalTimeline label={clt('approve.progress')} stateText={{ completed: '', current: '', upcoming: '' }} items={progress(clearance)} />
      {clearance.approval?.note ? <p className="hub__muted">{`${clt('approve.note')}: ${clearance.approval.note}`}</p> : null}
    </Panel>
  )
}

/** Step 3: the checks, and the officer's decision. The buttons are the page's. */
export function ValidateApproveStep({ clearance }: { clearance: Clearance }) {
  const { readiness, actions, status } = clearance
  return (
    <StepSection title={clt('steps.approve')} description={clt(status === 'draft' ? 'approve.description' : 'approve.pendingDescription')}>
      {actions.decide ? (
        <InfoCallout tone={clearance.approval?.overdue ? 'warning' : 'info'} title={clt('approve.yours')}>
          <p>{clt('approve.yoursText')}</p>
        </InfoCallout>
      ) : null}
      <Panel title={clt('approve.checks')}>
        <StatusChecklist label={clt('approve.checks')} statusText={{ passed: clt('readiness.met'), failed: clt('readiness.notMet') }} items={clearanceChecks(clearance)} />
      </Panel>
      {readiness ? <ReadinessResult readiness={readiness} stopped /> : null}
      <ApprovalProgress clearance={clearance} />
    </StepSection>
  )
}
