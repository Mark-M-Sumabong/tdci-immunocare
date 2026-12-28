import { useState, type ReactNode } from 'react'
import { DetailPanel } from '../../../../components/DetailPanel.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { SectionFailed } from '../../../../components/feedback/SectionFailed.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { VerticalTimeline } from '../../../../components/feedback/VerticalTimeline.tsx'
import { InitialsAvatar } from '../../../../components/layout/EntitySummaryStrip.tsx'
import { KeyValueList } from '../../../../components/layout/KeyValueCard.tsx'
import { FilterTabs } from '../../../../components/navigation/FilterTabs.tsx'
import { formatDate, formatMoment } from '../../create/format.ts'
import { stepBadge, stepTime } from '../../detail/actions/actionText.ts'
import type { ApprovalStep } from '../../detail/actions/types.ts'
import '../../detail/RequestDetailPage.css'
import { PriorityBadge } from '../../PriorityBadge.tsx'
import { crewInitials } from '../../tracking/hub/hubQuery.ts'
import { appointmentText } from '../../tracking/hub/hubText.ts'
import { useKept, type Kept } from '../../tracking/hub/useKept.ts'
import type { RequestPreview } from '../../tracking/types.ts'
import type { ApprovalsServices } from '../services/index.ts'
import type { ApprovalInfo, ApprovalItem, BulkAction } from '../types.ts'
import { ApprovalActionBar } from './ApprovalActionBar.tsx'
import { ApprovalDocuments } from './ApprovalDocuments.tsx'
import { ApprovalInsightCard } from './ApprovalInsightCard.tsx'
import { ApprovalSummaryCard } from './ApprovalSummaryCard.tsx'
import { ApprovalTime } from './ApprovalsTable.tsx'
import { approvalFlow, kindLabel, qt, statusBadge } from './queueText.ts'

const TABS = ['flow', 'info', 'documents'] as const

type PreviewTab = (typeof TABS)[number]

type ApprovalPreviewPanelProps = {
  /** The row clicked, or its newest version in the list. */
  item: ApprovalItem
  /** Goes up after every decision, so everything here is read again. */
  round: number
  services: ApprovalsServices
  onDecide: (action: BulkAction, item: ApprovalItem) => void
  canClarify: boolean
  onClarify: (item: ApprovalItem) => void
  onClose: () => void
}

/**
 * The preview (Screen 1): beside the table on wide screens, a drawer on small ones, with its own buttons. It never
 * shows results or costs. The checklist and the suggestion are only for someone who could decide the request now.
 */
export function ApprovalPreviewPanel({ item, round, services, onDecide, canClarify, onClarify, onClose }: ApprovalPreviewPanelProps) {
  const isNew = item.kind === 'NewRequest'
  const info = useKept(`${item.requestId}-${round}`, (signal) => services.approval.info(item.requestId, signal))
  // The row may be older than what this panel shows. The buttons and the version follow what is on screen.
  const read = info.value?.requestId === item.requestId ? info.value : null
  const current: ApprovalItem = isNew && read ? { ...item, version: read.version, status: read.status, allowedActions: read.allowedActions } : item
  return (
    <DetailPanel
      title={item.requestNumber}
      subtitle={kindLabel(item) ?? undefined}
      onClose={onClose}
      closeLabel={qt('preview.close')}
      className="hub__preview approvals-preview print-hidden"
      actions={<ApprovalActionBar compact items={[current]} canBulk={false} onDecide={(action) => onDecide(action, current)} canClarify={canClarify} onClarify={() => onClarify(current)} />}
    >
      {/* Another item starts empty: one request's details never stand under another's number. */}
      <PreviewBody key={item.itemKey} item={current} info={{ ...info, value: read }} round={round} services={services} />
    </DetailPanel>
  )
}

type PreviewBodyProps = { item: ApprovalItem; info: Kept<ApprovalInfo>; round: number; services: ApprovalsServices }

function PreviewBody({ item, info, round, services }: PreviewBodyProps) {
  // The flow is the request's own, so a change opens on its steps.
  const [tab, setTab] = useState<PreviewTab>(item.kind === 'NewRequest' ? 'flow' : 'info')
  const [documentCount, setDocumentCount] = useState<number | null>(null)
  const preview = useKept(`${item.requestId}-${round}`, (signal) => services.preview.get(item.requestId, 'tracking', signal))
  const crew = preview.value?.header.crew
  const appointment = appointmentText(item.clinic)
  return (
    <>
      <div className="approvals-preview__badges">
        <StatusBadge {...statusBadge(item.status)} />
        {item.escalated ? <StatusBadge label={qt('escalated')} tone="danger" /> : null}
        <PriorityBadge priority={item.priority} prefix={`${qt('preview.priority')}:`} />
      </div>
      <section className="hub__preview-crew" aria-label={qt('preview.crew')}>
        <InitialsAvatar initials={crew?.initials ?? crewInitials(item.crew.name)} size={44} />
        <div className="hub__stack">
          <span className="hub__strong">{crew?.displayName ?? item.crew.name}</span>
          <span className="hub__muted">{qt('preview.crewId', { code: item.crew.code })}</span>
          {crew ? <span className="hub__muted">{[crew.position, crew.vesselName].filter(Boolean).join(' · ')}</span> : null}
        </div>
      </section>
      <dl className="hub__preview-facts">
        <Fact label={qt('preview.service')}>{item.serviceType.name}</Fact>
        <Fact label={qt('preview.clinic')}>
          {item.clinic?.name ?? qt('table.noClinic')}
          {appointment ? <span className="hub__muted"> · {appointment}</span> : null}
        </Fact>
        <Fact label={qt('preview.requestedBy')}>
          {info.value?.submittedByName ?? item.submittedByName ?? qt('table.someone')}
          <span className="hub__muted"> · {item.department.name}</span>
        </Fact>
        <Fact label={qt('preview.target')}>{formatDate(item.targetDate)}</Fact>
      </dl>
      <FilterTabs
        className="hub__preview-tabs"
        label={qt('preview.tabsLabel')}
        activeId={tab}
        tabs={TABS.map((id) => ({ id, label: id === 'documents' && documentCount !== null ? qt('preview.documentsCount', { count: documentCount }) : qt(`preview.tabs.${id}`) }))}
        onChange={setTab}
      />
      <div className="hub__preview-sections">
        {tab === 'flow' ? <FlowTab info={info} preview={preview} /> : null}
        {tab === 'info' ? (
          item.kind === 'NewRequest' ? (
            <Loaded kept={info}>{(value) => <NewRequestInfo info={value} />}</Loaded>
          ) : (
            <ChangeInfo item={item} round={round} services={services} />
          )
        ) : null}
        {tab === 'documents' ? <ApprovalDocuments requestId={item.requestId} round={round} service={services.requests} onCount={setDocumentCount} /> : null}
        {item.allowedActions.includes('approve') ? <Assessment requestId={item.requestId} round={round} services={services} /> : null}
      </div>
    </>
  )
}

function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <>
      <dt>{label}</dt>
      <dd>{children}</dd>
    </>
  )
}

/** What was loaded, or that it is on its way, or why it isn't there. */
function Loaded<T>({ kept, children }: { kept: Kept<T>; children: (value: T) => ReactNode }) {
  if (kept.error) {
    return (
      <InfoCallout tone="danger">
        <p>{qt('preview.loadFailed', { message: kept.error })}</p>
        <button type="button" className="button button--small" onClick={kept.retry}>
          {qt('preview.retry')}
        </button>
      </InfoCallout>
    )
  }
  return kept.value === null ? <p role="status">{qt('preview.loading')}</p> : <>{children(kept.value)}</>
}

function FlowTab({ info, preview }: { info: Kept<ApprovalInfo>; preview: Kept<RequestPreview> }) {
  return (
    <Loaded kept={info}>
      {(approval) => (
        <Loaded kept={preview}>
          {(value) => {
            const steps = value.sections.find((section) => section.type === 'processTrackingDetails')
            const failed = steps?.error === true
            return (
              <>
                <VerticalTimeline
                  label={qt('flow.label')}
                  stateText={{ completed: qt('flow.states.completed'), current: qt('flow.states.current'), upcoming: qt('flow.states.upcoming'), stopped: qt('flow.states.stopped') }}
                  items={approvalFlow(approval, steps && !steps.error ? steps.data.rows : [])}
                />
                {failed ? <SectionFailed message={qt('preview.loadFailed', { message: '' })} /> : null}
              </>
            )
          }}
        </Loaded>
      )}
    </Loaded>
  )
}

function NewRequestInfo({ info }: { info: ApprovalInfo }) {
  const status = statusBadge(info.status).label
  const name = info.decidedByName ?? qt('table.someone')
  const pending = info.status === 'Pending' || info.status === 'ClarificationRequested' || info.status === 'Revised'
  return (
    <>
      <KeyValueList
        rows={[
          { id: 'policy', label: qt('info.policy'), value: qt('info.newRequest') },
          { id: 'step', label: qt('info.step'), value: qt('info.newRequestStep') },
          { id: 'approvers', label: qt('info.approvers'), value: info.approverRoles.join(', ') || qt('info.noApprovers') },
          { id: 'submitted', label: qt('info.submitted'), value: info.submittedAt ? formatMoment(info.submittedAt) : null },
          ...(info.time
            ? [
                { id: 'due', label: qt('info.due'), value: info.time.dueAt ? formatMoment(info.time.dueAt) : null },
                { id: 'time', label: qt('info.timeLeft'), value: <ApprovalTime time={info.time} /> },
              ]
            : []),
          {
            id: 'decision',
            label: qt('info.decision'),
            value: pending
              ? qt('info.noDecision')
              : info.decidedAt
                ? qt('info.decided', { status, name, time: formatMoment(info.decidedAt) })
                : qt('info.noRecord', { status }),
          },
        ]}
      />
      {info.ownRequest && pending ? <p className="hub__note">{qt('info.own')}</p> : null}
    </>
  )
}

const STEP_STATES: Record<ApprovalStep['status'], 'completed' | 'current' | 'upcoming' | 'stopped'> = {
  Waiting: 'upcoming',
  Pending: 'current',
  Approved: 'completed',
  Acknowledged: 'completed',
  Rejected: 'stopped',
  Skipped: 'upcoming',
}

/** A change's approval, step by step. It is decided on its own page, where its effect is shown. */
function ChangeInfo({ item, round, services }: { item: ApprovalItem; round: number; services: ApprovalsServices }) {
  const change = useKept(`${item.changeRequestId}-${round}`, (signal) => services.changes.get(item.changeRequestId ?? 0, signal))
  return (
    <Loaded kept={change}>
      {({ approval, submittedAt, submittedByName }) => {
        const steps = approval?.steps ?? []
        return (
          <>
            <KeyValueList
              rows={[
                { id: 'policy', label: qt('info.policy'), value: qt('info.change', { kind: kindLabel(item) }) },
                { id: 'step', label: qt('info.step'), value: qt('info.changeStep', { level: item.level, total: steps.length }) },
                { id: 'submitted', label: qt('info.submitted'), value: [submittedByName, submittedAt ? formatMoment(submittedAt) : null].filter(Boolean).join(' · ') },
                ...(item.time ? [{ id: 'time', label: qt('info.timeLeft'), value: <ApprovalTime time={item.time} /> }] : []),
              ]}
            />
            <VerticalTimeline
              label={qt('info.steps')}
              stateText={{ completed: '', current: '', upcoming: '', stopped: '' }}
              items={steps.map((step) => ({
                id: String(step.level),
                label: step.approverLabel,
                state: STEP_STATES[step.status],
                description: [stepBadge(step).label, step.decidedByName].filter(Boolean).join(' · '),
                time: step.decidedAt || step.dueAt ? stepTime(step) : undefined,
              }))}
            />
          </>
        )
      }}
    </Loaded>
  )
}

/** The checklist and what it suggests, read again after every decision. */
function Assessment({ requestId, round, services }: { requestId: number; round: number; services: ApprovalsServices }) {
  const summary = useKept(`${requestId}-${round}`, (signal) => services.approval.summary(requestId, signal))
  return (
    <Loaded kept={summary}>
      {(value) => (
        <>
          <ApprovalSummaryCard checks={value.checks} />
          <ApprovalInsightCard summary={value} />
        </>
      )}
    </Loaded>
  )
}
