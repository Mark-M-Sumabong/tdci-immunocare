import {
  BadgeCheck,
  CalendarCheck,
  Check,
  CheckCircle2,
  CircleAlert,
  ClipboardList,
  Download,
  Eye,
  FileCheck,
  FilePlus,
  FileText,
  Info,
  ListChecks,
  Route,
  Send,
  Sparkles,
  Timer,
  UserCheck,
  X,
  XCircle,
} from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { DeltaIndicator } from '../../../components/feedback/DeltaIndicator.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { VerticalTimeline, type TimelineState, type VerticalTimelineItem } from '../../../components/feedback/VerticalTimeline.tsx'
import { FileList, FileRow } from '../../../components/files/FileList.tsx'
import { formatFileSize } from '../../../components/files/fileSize.ts'
import { ActionCard } from '../../../components/layout/ActionCard.tsx'
import { KeyValueCard } from '../../../components/layout/KeyValueCard.tsx'
import { formatDate, formatMoment, formatTime } from '../create/format.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { isRestrictedDocument } from '../types/requestDetail.ts'
import type {
  ApprovalDetails,
  CancellationDetails,
  ClearanceReadiness,
  CreationDetails,
  InformationAtCreation,
  InitialDocument,
  InitiationSummary,
  NextAction,
  OverviewSection,
  OverviewTimelineItem,
  OverviewTimelineState,
  ReadableStageDocument,
  RejectionDetails,
  RequestAction,
  RequestedSchedule,
  RequestOverview,
  SlaTurnaround,
} from '../types/requestDetail.ts'
import { readinessLabel, readinessTone, statusLabel } from '../statusConfig.ts'
import {
  approverText,
  coverageLabel,
  dt,
  formatDays,
  milestoneLabel,
  remainingText,
  requestKindLabel,
  slaFinalText,
  slaLabel,
  slaTone,
} from './detailText.ts'
import { ExaminationProgressCard } from './examinationCards.tsx'
import { FinalDetailsCard } from './finalCards.tsx'
import { PriorityBadge } from '../PriorityBadge.tsx'
import { ExaminationResultsCard, ResultsClearanceDetailsCard } from './resultsCards.tsx'
import { ClinicScheduleDetailsCard, ScheduledProceduresCard, StageDocumentsCard } from './scheduledCards.tsx'
import { useDocumentViewer } from './useDocumentViewer.tsx'
import type { LoadState } from './useRequestDetail.ts'

type OverviewTabProps = {
  requestId: number
  state: LoadState<RequestOverview>
  onRetry: () => void
  service: RequestDetailService
  /** The viewer's allowed actions (from the frame); the cards repeat some of them. */
  actions: RequestAction[]
  onAction: (action: RequestAction) => void
  /** Opens Create Medical Request, for a follow-up (R12); left out where the wizard can't be opened. */
  onCreateRequest?: () => void
}

/**
 * The Overview tab (medical-request-detail.md, sections 3.2 and 9): the status's layout, one card per section, in
 * the API's order, everything as the API worked it out.
 */
export function OverviewTab({ requestId, state, onRetry, service, actions, onAction, onCreateRequest }: OverviewTabProps) {
  if (state.kind === 'loading') {
    return (
      <p className="request-detail__status" role="status">
        {dt('overview.loading')}
      </p>
    )
  }
  if (state.kind !== 'loaded') {
    const message =
      state.kind === 'not-found'
        ? dt('problems.notFound')
        : state.kind === 'forbidden'
          ? dt('problems.forbidden')
          : dt('overview.loadFailed', { message: state.message })
    return (
      <div className="request-detail__problem" role="alert">
        <CircleAlert size={18} aria-hidden="true" />
        <p>{message}</p>
        {state.kind === 'error' ? (
          <button type="button" className="button button--small" onClick={onRetry}>
            {dt('problems.retry')}
          </button>
        ) : null}
      </div>
    )
  }

  // The readable stage documents, for the cards that open one (the clearance certificate).
  const documents = state.value.sections.flatMap((section) =>
    section.type === 'stageDocuments' || section.type === 'finalDocuments'
      ? section.data.documents.filter((document): document is ReadableStageDocument => !isRestrictedDocument(document))
      : [],
  )

  return (
    <div className="request-overview">
      {state.value.sections.map((section) => (
        <SectionCard
          key={section.type}
          section={section}
          documents={documents}
          requestId={requestId}
          service={service}
          actions={actions}
          onAction={onAction}
          onCreateRequest={onCreateRequest}
        />
      ))}
    </div>
  )
}

type SectionCardProps = Pick<OverviewTabProps, 'requestId' | 'service' | 'actions' | 'onAction' | 'onCreateRequest'> & {
  section: OverviewSection
  documents: ReadableStageDocument[]
}

/** The section registry: each section type and its card. */
function SectionCard({ section, documents, requestId, service, actions, onAction, onCreateRequest }: SectionCardProps) {
  switch (section.type) {
    case 'creationDetails':
      return <CreationDetailsCard creation={section.data} />
    case 'initiationSummary':
      return <InitiationSummaryCard initiation={section.data} />
    case 'requestTimeline':
      return <TimelineCard timeline={section.data.items} />
    case 'informationAtCreation':
      return <InformationCard information={section.data} />
    case 'initialDocuments':
      return (
        <DocumentsCard
          requestId={requestId}
          documents={section.data.documents}
          service={service}
          texts={{ title: dt('overview.documents.title'), listLabel: dt('overview.documents.listLabel'), none: dt('overview.documents.none') }}
          meta={(document) => dt('overview.documents.meta', { type: document.documentType, size: formatFileSize(document.sizeBytes) })}
        />
      )
    case 'nextAction':
      return <NextActionCard nextAction={section.data} actions={actions} onAction={onAction} onCreateRequest={onCreateRequest} />
    case 'approvalDetails':
      return <ApprovalDetailsCard approval={section.data} />
    case 'requestedSchedule':
      return <RequestedScheduleCard schedule={section.data} />
    case 'slaTurnaround':
      return <SlaTurnaroundCard sla={section.data} />
    case 'stageDocuments':
      return (
        <StageDocumentsCard
          requestId={requestId}
          documents={section.data.documents}
          service={service}
          canUpload={actions.includes('upload-document')}
          onUpload={() => onAction('upload-document')}
        />
      )
    case 'rejectionDetails':
      return <RejectionDetailsCard rejection={section.data} />
    case 'cancellationDetails':
      return <CancellationDetailsCard cancellation={section.data} />
    case 'clinicScheduleDetails':
      return <ClinicScheduleDetailsCard schedule={section.data} />
    case 'scheduledProcedures':
      return <ScheduledProceduresCard procedures={section.data.procedures} />
    case 'examinationProgress':
      return <ExaminationProgressCard progress={section.data} />
    case 'resultsClearanceDetails':
      return <ResultsClearanceDetailsCard requestId={requestId} details={section.data} documents={documents} service={service} />
    case 'examinationResults':
      return <ExaminationResultsCard results={section.data} />
    case 'finalDetails':
      return <FinalDetailsCard requestId={requestId} details={section.data} documents={documents} service={service} />
    case 'examinationSummary':
      return <ExaminationResultsCard results={section.data} final />
    case 'finalDocuments':
      // A closed request takes no uploads (F2); the frame then offers no upload-document anyway.
      return (
        <StageDocumentsCard
          requestId={requestId}
          documents={section.data.documents}
          service={service}
          canUpload={actions.includes('upload-document')}
          onUpload={() => onAction('upload-document')}
          title={dt('overview.finalDocuments.title')}
        />
      )
  }
}

function Moment({ at }: { at: string | null }) {
  return at ? <time dateTime={at}>{formatMoment(at)}</time> : null
}

/** An instant as a value, or null (so a key-value row shows its placeholder). */
function moment(at: string | null) {
  return at ? <Moment at={at} /> : null
}

function CreationDetailsCard({ creation }: { creation: CreationDetails }) {
  const text = (key: string) => dt(`overview.creation.${key}`)
  return (
    <KeyValueCard
      title={text('title')}
      titleIcon={<ClipboardList size={18} aria-hidden="true" />}
      rows={[
        { id: 'request-id', label: text('requestId'), value: creation.requestNumber },
        { id: 'requested-on', label: text('requestedOn'), value: <Moment at={creation.requestedAt} /> },
        { id: 'requested-by', label: text('requestedBy'), value: creation.requestedBy },
        { id: 'request-type', label: text('requestType'), value: requestKindLabel(creation.requestType.kind, creation.requestType.otherText) },
        { id: 'purpose', label: text('purpose'), value: creation.purpose },
        { id: 'vessel', label: text('vessel'), value: creation.vesselName },
        { id: 'priority', label: text('priority'), value: <PriorityBadge priority={creation.priority} /> },
        { id: 'coverage', label: text('coverage'), value: creation.coverage ? coverageLabel(creation.coverage) : null },
      ]}
    />
  )
}

function InitiationSummaryCard({ initiation }: { initiation: InitiationSummary }) {
  const { callout, checklist } = initiation
  return (
    <Panel title={dt('overview.initiation.title')} icon={<ListChecks size={18} aria-hidden="true" />}>
      <div className="request-overview__stack">
        <InfoCallout tone={callout.key === 'rejected' ? 'danger' : callout.key === 'completed' ? 'success' : 'info'}>
          <p>
            {dt(`overview.initiation.callout.${callout.key}`, {
              purpose: callout.params.purpose,
              approvers: approverText(callout.params.approverRoles),
            })}
          </p>
        </InfoCallout>
        <ul className="initiation-checklist" aria-label={dt('overview.initiation.checklistLabel')}>
          {checklist.map((item) => (
            <li key={item.key} className={`initiation-checklist__item${item.done ? '' : ' initiation-checklist__item--open'}`}>
              {item.done ? (
                <CheckCircle2 className="initiation-checklist__icon" size={16} aria-hidden="true" />
              ) : (
                <XCircle className="initiation-checklist__icon" size={16} aria-hidden="true" />
              )}
              <span>
                {dt(`overview.initiation.checklist.${item.key}`)}
                <span className="visually-hidden"> ({dt(item.done ? 'overview.initiation.done' : 'overview.initiation.notDone')})</span>
              </span>
            </li>
          ))}
        </ul>
      </div>
    </Panel>
  )
}

const TIMELINE_STATES: Record<OverviewTimelineState, TimelineState> = {
  completed: 'completed',
  next: 'current',
  'after-approval': 'upcoming',
  pending: 'upcoming',
  stopped: 'stopped',
}

function TimelineCard({ timeline }: { timeline: OverviewTimelineItem[] }) {
  const items: VerticalTimelineItem[] = timeline.map((item) => ({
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
  return (
    <Panel title={dt('overview.timeline.title')} icon={<Route size={18} aria-hidden="true" />}>
      {/* The state is written out in each item's description, so no extra screen-reader state text is needed. */}
      <VerticalTimeline items={items} label={dt('overview.timeline.title')} stateText={{ completed: '', current: '', upcoming: '' }} />
    </Panel>
  )
}

function InformationCard({ information }: { information: InformationAtCreation }) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.information.${key}`, options)
  return (
    <KeyValueCard
      title={text('title')}
      titleIcon={<Info size={18} aria-hidden="true" />}
      rows={[
        { id: 'purpose', label: text('purpose'), value: information.purpose },
        {
          id: 'target',
          label: text('targetCompletion'),
          value: `${formatDate(information.targetCompletion.date)} ${dt('summary.workingDays', { count: information.targetCompletion.workingDays })}`,
        },
        { id: 'sla-target', label: text('slaTarget'), value: text('slaTargetValue', { count: information.slaTargetWorkingDays }) },
        {
          id: 'sla-status',
          label: text('slaStatus'),
          value: <StatusBadge label={slaLabel(information.slaStatus)} tone={slaTone(information.slaStatus)} />,
        },
        {
          id: 'estimated',
          label: text('estimatedCompletion'),
          value: information.estimatedCompletion ? formatDate(information.estimatedCompletion) : text('afterApproval'),
        },
      ]}
    />
  )
}

type DocumentsCardProps<T extends InitialDocument> = {
  requestId: number
  documents: T[]
  service: RequestDetailService
  texts: { title: string; listLabel: string; none: string }
  /** The line under each file name. */
  meta: (document: T) => string
}

/** A card of the request's documents, each with View and Download through the audited content endpoint. */
function DocumentsCard<T extends InitialDocument>({ requestId, documents, service, texts, meta }: DocumentsCardProps<T>) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.documents.${key}`, options)
  const viewer = useDocumentViewer(requestId, service)

  return (
    <Panel title={texts.title} icon={<FileText size={18} aria-hidden="true" />}>
      {documents.length === 0 ? (
        <p className="request-overview__empty">{texts.none}</p>
      ) : (
        <FileList label={texts.listLabel}>
          {documents.map((document) => (
            <FileRow
              key={document.id}
              fileName={document.fileName}
              contentType={document.contentType}
              meta={meta(document)}
              actions={
                <>
                  <button
                    type="button"
                    className="button button--small print-hidden"
                    onClick={() => viewer.view(document)}
                    aria-label={text('view', { name: document.fileName })}
                  >
                    <Eye size={14} aria-hidden="true" />
                    {text('viewShort')}
                  </button>
                  <button
                    type="button"
                    className="button button--small print-hidden"
                    onClick={() => void viewer.download(document)}
                    aria-label={text('download', { name: document.fileName })}
                  >
                    <Download size={14} aria-hidden="true" />
                    {text('downloadShort')}
                  </button>
                </>
              }
            />
          ))}
        </FileList>
      )}
      {viewer.downloadError ? (
        <p className="request-overview__error" role="alert">
          {viewer.downloadError}
        </p>
      ) : null}
      {viewer.dialog}
    </Panel>
  )
}

type NextActionCardProps = Pick<OverviewTabProps, 'actions' | 'onAction' | 'onCreateRequest'> & { nextAction: NextAction }

/**
 * What happens next. An approver who may decide gets Approve and Reject here (A6), and someone who may schedule gets
 * Confirm Schedule (S12), as in the page header.
 */
function NextActionCard({ nextAction, actions, onAction, onCreateRequest }: NextActionCardProps) {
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
        shown.length > 0 || followUp ? (
          <>
            {followUp}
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

function ApprovalDetailsCard({ approval }: { approval: ApprovalDetails }) {
  const text = (key: string) => dt(`overview.approval.${key}`)
  return (
    <KeyValueCard
      title={text('title')}
      titleIcon={<BadgeCheck size={18} aria-hidden="true" />}
      rows={[
        { id: 'approved-on', label: text('approvedOn'), value: moment(approval.approvedAt) },
        { id: 'approved-by', label: text('approvedBy'), value: approval.approvedBy },
        { id: 'approver-role', label: text('approverRole'), value: approval.approverRoles.join(', ') },
        { id: 'note', label: text('note'), value: approval.note ?? text('noNote') },
      ]}
    />
  )
}

function RequestedScheduleCard({ schedule }: { schedule: RequestedSchedule }) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.schedule.${key}`, options)
  const clinic = schedule.clinic
  const address = clinic ? [clinic.address, clinic.city].filter(Boolean).join(', ') : ''
  return (
    <KeyValueCard
      title={text('title')}
      titleIcon={<CalendarCheck size={18} aria-hidden="true" />}
      rows={[
        { id: 'clinic', label: text('clinic'), value: clinic?.name },
        { id: 'address', label: text('address'), value: address },
        { id: 'date', label: text('date'), value: schedule.date ? formatDate(schedule.date) : null },
        {
          id: 'time',
          label: text('time'),
          value: schedule.startTime
            ? schedule.timeZoneId
              ? text('timeInZone', { time: formatTime(schedule.startTime), zone: schedule.timeZoneId })
              : formatTime(schedule.startTime)
            : null,
        },
        { id: 'package', label: text('package'), value: schedule.packageName },
        {
          id: 'status',
          label: text('status'),
          value: <StatusBadge label={text(`statusValue.${schedule.status}`)} tone="warning" />,
        },
      ]}
    />
  )
}

function SlaTurnaroundCard({ sla }: { sla: SlaTurnaround }) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.slaTurnaround.${key}`, options)
  // Once the recorded results stopped the clock (R6): the final turnaround, the stop time, and Met or Breached.
  const finalSla = slaFinalText(sla)
  // The final layout only (F7): the actual turnaround and its variance against the target, worked out by the server.
  const variance =
    sla.actualDays !== undefined && sla.varianceDays !== undefined && sla.variancePercent !== undefined
      ? { actual: sla.actualDays, days: sla.varianceDays, percent: sla.variancePercent }
      : null
  return (
    <KeyValueCard
      title={text('title')}
      titleIcon={<Timer size={18} aria-hidden="true" />}
      rows={[
        { id: 'target', label: text('target'), value: text('days', { days: sla.targetWorkingDays }) },
        // Final layout: the actual turnaround and its variance replace Elapsed Time (the same number).
        ...(variance
          ? [
              { id: 'actual', label: text('actual'), value: text('days', { days: formatDays(variance.actual) }) },
              {
                id: 'variance',
                label: text('variance'),
                value: (
                  <DeltaIndicator
                    value={text('varianceDays', {
                      sign: variance.days > 0 ? '+' : variance.days < 0 ? '−' : '',
                      days: formatDays(Math.abs(variance.days)),
                    })}
                    label={
                      variance.days < 0
                        ? text('faster', { percent: variance.percent })
                        : variance.days > 0
                          ? text('slower', { percent: variance.percent })
                          : text('onTarget')
                    }
                    direction={variance.days < 0 ? 'better' : variance.days > 0 ? 'worse' : 'even'}
                  />
                ),
              },
            ]
          : [
              {
                id: 'elapsed',
                label: text('elapsed'),
                value: sla.elapsedDays !== null ? text('days', { days: formatDays(sla.elapsedDays) }) : remainingText(sla),
              },
            ]),
        finalSla && sla.stoppedAt
          ? { id: 'stopped', label: text('stoppedAt'), value: <Moment at={sla.stoppedAt} /> }
          : { id: 'remaining', label: text('remaining'), value: remainingText(sla) },
        { id: 'due', label: text('due'), value: sla.dueDate ? formatDate(sla.dueDate) : null },
        { id: 'status', label: text('status'), value: <StatusBadge label={slaLabel(sla.status)} tone={slaTone(sla.status)} /> },
      ]}
    />
  )
}

/** Who cancelled the request, when, from which status and why (medical-request-actions.md, C6). */
function CancellationDetailsCard({ cancellation }: { cancellation: CancellationDetails }) {
  const text = (key: string) => dt(`overview.cancellation.${key}`)
  return (
    <KeyValueCard
      title={text('title')}
      titleIcon={<XCircle size={18} aria-hidden="true" />}
      rows={[
        { id: 'cancelled-on', label: text('cancelledOn'), value: moment(cancellation.cancelledAt) },
        { id: 'cancelled-by', label: text('cancelledBy'), value: cancellation.cancelledBy },
        { id: 'cancelled-from', label: text('cancelledFrom'), value: cancellation.fromStatus ? statusLabel(cancellation.fromStatus) : null },
        { id: 'reason', label: text('reason'), value: cancellation.reason },
        { id: 'note', label: text('note'), value: cancellation.note },
      ]}
    />
  )
}

function RejectionDetailsCard({ rejection }: { rejection: RejectionDetails }) {
  const text = (key: string) => dt(`overview.rejection.${key}`)
  return (
    <KeyValueCard
      title={text('title')}
      titleIcon={<XCircle size={18} aria-hidden="true" />}
      rows={[
        { id: 'rejected-on', label: text('rejectedOn'), value: moment(rejection.rejectedAt) },
        { id: 'rejected-by', label: text('rejectedBy'), value: rejection.rejectedBy },
        { id: 'reason', label: text('reason'), value: rejection.reason },
      ]}
    />
  )
}
