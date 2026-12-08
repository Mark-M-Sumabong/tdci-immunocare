import { useEffect, useRef, useState } from 'react'
import {
  BadgeCheck,
  CalendarCheck,
  Check,
  CheckCircle2,
  CircleAlert,
  ClipboardList,
  Download,
  Eye,
  FileText,
  Info,
  ListChecks,
  Route,
  Sparkles,
  Timer,
  X,
  XCircle,
} from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { VerticalTimeline, type TimelineState, type VerticalTimelineItem } from '../../../components/feedback/VerticalTimeline.tsx'
import { FileList, FileRow } from '../../../components/files/FileList.tsx'
import { FilePreviewDialog, type FilePreviewState } from '../../../components/files/FilePreviewDialog.tsx'
import { formatFileSize } from '../../../components/files/fileSize.ts'
import { ActionCard } from '../../../components/layout/ActionCard.tsx'
import { KeyValueCard } from '../../../components/layout/KeyValueCard.tsx'
import { formatDate, formatMoment, formatTime } from '../create/format.ts'
import { describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type {
  ApprovalDetails,
  ContentDisposition,
  CreationDetails,
  InformationAtCreation,
  InitialDocument,
  InitiationSummary,
  NextAction,
  OverviewSection,
  OverviewTimelineItem,
  OverviewTimelineState,
  RejectionDetails,
  RequestDecision,
  RequestedSchedule,
  RequestOverview,
  SlaTurnaround,
  StageDocument,
} from '../types/requestDetail.ts'
import {
  approverText,
  coverageLabel,
  dt,
  formatDays,
  milestoneLabel,
  priorityLabel,
  remainingText,
  requestKindLabel,
  slaLabel,
  slaTone,
} from './detailText.ts'
import type { LoadState } from './useRequestDetail.ts'

type OverviewTabProps = {
  requestId: number
  state: LoadState<RequestOverview>
  onRetry: () => void
  service: RequestDetailService
  /** The decisions the viewer may take (from the frame's allowed actions); shown in the Next Action card. */
  decisions: RequestDecision[]
  onDecide: (decision: RequestDecision) => void
}

/**
 * The Overview tab (medical-request-detail.md, sections 3.2 and 9): the status's layout, one card per section, in
 * the API's order, everything as the API worked it out.
 */
export function OverviewTab({ requestId, state, onRetry, service, decisions, onDecide }: OverviewTabProps) {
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

  return (
    <div className="request-overview">
      {state.value.sections.map((section) => (
        <SectionCard key={section.type} section={section} requestId={requestId} service={service} decisions={decisions} onDecide={onDecide} />
      ))}
    </div>
  )
}

type SectionCardProps = Pick<OverviewTabProps, 'requestId' | 'service' | 'decisions' | 'onDecide'> & { section: OverviewSection }

/** The section registry: each section type and its card. */
function SectionCard({ section, requestId, service, decisions, onDecide }: SectionCardProps) {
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
      return <NextActionCard nextAction={section.data} decisions={decisions} onDecide={onDecide} />
    case 'approvalDetails':
      return <ApprovalDetailsCard approval={section.data} />
    case 'requestedSchedule':
      return <RequestedScheduleCard schedule={section.data} />
    case 'slaTurnaround':
      return <SlaTurnaroundCard sla={section.data} />
    case 'stageDocuments':
      return <StageDocumentsCard requestId={requestId} documents={section.data.documents} service={service} />
    case 'rejectionDetails':
      return <RejectionDetailsCard rejection={section.data} />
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
        { id: 'priority', label: text('priority'), value: priorityLabel(creation.priority) },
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

type Preview = { document: InitialDocument; state: FilePreviewState }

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
  const [preview, setPreview] = useState<Preview | null>(null)
  const [downloadError, setDownloadError] = useState<string | null>(null)

  // The preview's object URL and request: revoked and aborted when it closes or the tab unmounts.
  const previewUrl = useRef<string | null>(null)
  const previewRequest = useRef<AbortController | null>(null)
  const releasePreview = () => {
    previewRequest.current?.abort()
    previewRequest.current = null
    if (previewUrl.current) {
      URL.revokeObjectURL(previewUrl.current)
      previewUrl.current = null
    }
  }
  useEffect(
    () => () => {
      previewRequest.current?.abort()
      if (previewUrl.current) {
        URL.revokeObjectURL(previewUrl.current)
      }
    },
    [],
  )

  const fetchFile = async (document: InitialDocument, disposition: ContentDisposition, signal?: AbortSignal) => {
    const blob = await service.documentContent(requestId, document.id, disposition, signal)
    // Typed as the API detected it at upload, so the browser shows a PDF as a PDF.
    return new Blob([blob], { type: document.contentType })
  }

  const openPreview = (document: InitialDocument) => {
    releasePreview()
    const controller = new AbortController()
    previewRequest.current = controller
    setPreview({ document, state: { kind: 'loading' } })
    fetchFile(document, 'inline', controller.signal).then(
      (blob) => {
        if (controller.signal.aborted) {
          return
        }
        previewUrl.current = URL.createObjectURL(blob)
        setPreview({ document, state: { kind: 'ready', url: previewUrl.current } })
      },
      () => {
        if (!controller.signal.aborted) {
          setPreview({ document, state: { kind: 'error' } })
        }
      },
    )
  }

  const closePreview = () => {
    releasePreview()
    setPreview(null)
  }

  const download = async (document: InitialDocument) => {
    setDownloadError(null)
    try {
      // Fetched again as a download, so the access log records a download, not a view.
      const url = URL.createObjectURL(await fetchFile(document, 'attachment'))
      const link = window.document.createElement('a')
      link.href = url
      link.download = document.fileName
      link.click()
      // Give the browser a moment to start the download before the URL goes.
      window.setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch (error) {
      setDownloadError(text('downloadFailed', { message: describeProblem(error) }))
    }
  }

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
                    onClick={() => openPreview(document)}
                    aria-label={text('view', { name: document.fileName })}
                  >
                    <Eye size={14} aria-hidden="true" />
                    {text('viewShort')}
                  </button>
                  <button
                    type="button"
                    className="button button--small print-hidden"
                    onClick={() => void download(document)}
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
      {downloadError ? (
        <p className="request-overview__error" role="alert">
          {downloadError}
        </p>
      ) : null}
      {preview ? (
        <FilePreviewDialog
          title={preview.document.fileName}
          contentType={preview.document.contentType}
          state={preview.state}
          texts={{
            loading: text('preview.loading'),
            failed: text('preview.failed'),
            frameTitle: text('preview.frameTitle', { name: preview.document.fileName }),
            imageAlt: text('preview.imageAlt', { name: preview.document.fileName }),
            unsupported: text('preview.unsupported'),
            download: text('preview.download'),
            close: text('preview.close'),
          }}
          onDownload={() => void download(preview.document)}
          onClose={closePreview}
        />
      ) : null}
    </Panel>
  )
}

type NextActionCardProps = { nextAction: NextAction; decisions: RequestDecision[]; onDecide: (decision: RequestDecision) => void }

/** What happens next. An approver who may decide gets Approve and Reject here (A6), as in the page header. */
function NextActionCard({ nextAction, decisions, onDecide }: NextActionCardProps) {
  const { key, params } = nextAction
  const item = (part: 'heading' | 'description', options?: Record<string, unknown>) => dt(`overview.nextAction.items.${key}.${part}`, options)
  const scheduled = params.appointmentDate && params.clinicName ? { date: formatDate(params.appointmentDate), clinic: params.clinicName } : null
  const description =
    key === 'examination-scheduled' || key === 'awaiting-clinic-scheduling'
      ? scheduled
        ? item('description', scheduled)
        : dt('overview.nextAction.scheduleUnknown')
      : item('description', { approvers: approverText(params.approverRoles) })
  const tone = key === 'request-rejected' ? 'danger' : key === 'request-cancelled' || key === 'none' ? 'info' : 'accent'

  return (
    <ActionCard
      title={dt('overview.nextAction.title')}
      titleIcon={<Sparkles size={18} aria-hidden="true" />}
      heading={item('heading')}
      description={<p>{description}</p>}
      tone={tone}
      actions={
        decisions.length > 0 ? (
          <>
            {decisions.includes('approve') ? (
              <button type="button" className="button button--primary" onClick={() => onDecide('approve')}>
                <Check size={16} aria-hidden="true" />
                {dt('actions.approve')}
              </button>
            ) : null}
            {decisions.includes('reject') ? (
              <button type="button" className="button request-detail__action--danger" onClick={() => onDecide('reject')}>
                <X size={16} aria-hidden="true" />
                {dt('actions.reject')}
              </button>
            ) : null}
          </>
        ) : undefined
      }
    />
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

function SlaTurnaroundCard({ sla }: { sla: SlaTurnaround }) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.slaTurnaround.${key}`, options)
  return (
    <KeyValueCard
      title={text('title')}
      titleIcon={<Timer size={18} aria-hidden="true" />}
      rows={[
        { id: 'target', label: text('target'), value: text('days', { days: sla.targetWorkingDays }) },
        {
          id: 'elapsed',
          label: text('elapsed'),
          value: sla.elapsedDays !== null ? text('days', { days: formatDays(sla.elapsedDays) }) : remainingText(sla),
        },
        { id: 'remaining', label: text('remaining'), value: remainingText(sla) },
        { id: 'due', label: text('due'), value: sla.dueDate ? formatDate(sla.dueDate) : null },
        { id: 'status', label: text('status'), value: <StatusBadge label={slaLabel(sla.status)} tone={slaTone(sla.status)} /> },
      ]}
    />
  )
}

function StageDocumentsCard({ requestId, documents, service }: { requestId: number; documents: StageDocument[]; service: RequestDetailService }) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.stageDocuments.${key}`, options)
  return (
    <DocumentsCard
      requestId={requestId}
      documents={documents}
      service={service}
      texts={{ title: text('title'), listLabel: text('listLabel'), none: text('none') }}
      meta={(document) =>
        text('meta', {
          type: document.documentType,
          size: formatFileSize(document.sizeBytes),
          stage: text(`stage.${document.stage}`),
          uploaded: formatMoment(document.uploadedAt),
        })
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
