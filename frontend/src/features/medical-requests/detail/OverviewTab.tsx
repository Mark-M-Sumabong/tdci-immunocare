import {
  BadgeCheck,
  CalendarCheck,
  CheckCircle2,
  CircleAlert,
  ClipboardList,
  Download,
  Eye,
  FileText,
  Info,
  ListChecks,
  Timer,
  XCircle,
} from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { DeltaIndicator } from '../../../components/feedback/DeltaIndicator.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { FileList, FileRow } from '../../../components/files/FileList.tsx'
import { formatFileSize } from '../../../components/files/fileSize.ts'
import { KeyValueCard } from '../../../components/layout/KeyValueCard.tsx'
import { formatDate, formatTime } from '../create/format.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { isRestrictedDocument } from '../types/requestDetail.ts'
import type {
  ApprovalDetails,
  CancellationDetails,
  CreationDetails,
  InformationAtCreation,
  InitialDocument,
  InitiationSummary,
  OverviewSection,
  ReadableStageDocument,
  RejectionDetails,
  RequestAction,
  RequestedSchedule,
  RequestOverview,
  SlaTurnaround,
} from '../types/requestDetail.ts'
import { statusLabel } from '../statusConfig.ts'
import {
  approverText,
  coverageLabel,
  dt,
  formatDays,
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
import { Moment, NextActionCard, TimelineCard } from './sharedCards.tsx'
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
  /** Opens the Cancel page, which keeps a cancelled request's summary. */
  onOpenCancellation?: () => void
}

/**
 * The Overview tab (medical-request-detail.md, sections 3.2 and 9): the status's layout, one card per section, in
 * the API's order, everything as the API worked it out.
 */
export function OverviewTab({ requestId, state, onRetry, service, actions, onAction, onCreateRequest, onOpenCancellation }: OverviewTabProps) {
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
          onOpenCancellation={onOpenCancellation}
        />
      ))}
    </div>
  )
}

type SectionCardProps = Pick<OverviewTabProps, 'requestId' | 'service' | 'actions' | 'onAction' | 'onCreateRequest' | 'onOpenCancellation'> & {
  section: OverviewSection
  documents: ReadableStageDocument[]
}

/** The section registry: each section type and its card. */
function SectionCard({ section, documents, requestId, service, actions, onAction, onCreateRequest, onOpenCancellation }: SectionCardProps) {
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
      return <CancellationDetailsCard cancellation={section.data} onOpen={onOpenCancellation} />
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

/** `title` where the page names it otherwise (View Tracking's "SLA Summary"). */
export function SlaTurnaroundCard({ sla, title }: { sla: SlaTurnaround; title?: string }) {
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
      title={title ?? text('title')}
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
export function CancellationDetailsCard({ cancellation, onOpen }: { cancellation: CancellationDetails; onOpen?: () => void }) {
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
      footer={
        onOpen ? (
          <button type="button" className="button button--small print-hidden" onClick={onOpen}>
            {text('open')}
          </button>
        ) : undefined
      }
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
