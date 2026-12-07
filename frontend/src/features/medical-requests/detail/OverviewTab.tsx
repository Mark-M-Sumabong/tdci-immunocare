import { useEffect, useRef, useState } from 'react'
import {
  CalendarClock,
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
import { formatDate, formatMoment } from '../create/format.ts'
import { describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { ContentDisposition, InitialDocument, OverviewTimelineState, RequestOverview } from '../types/requestDetail.ts'
import {
  approverText,
  coverageLabel,
  dt,
  milestoneLabel,
  priorityLabel,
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
}

/** The Overview tab (medical-request-detail.md, section 3.2): six cards, everything as the API worked it out. */
export function OverviewTab({ requestId, state, onRetry, service }: OverviewTabProps) {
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

  const overview = state.value
  return (
    <div className="request-overview">
      <CreationDetailsCard creation={overview.creation} />
      <InitiationSummaryCard initiation={overview.initiation} />
      <TimelineCard timeline={overview.timeline} />
      <InformationCard information={overview.informationAtCreation} />
      <DocumentsCard requestId={requestId} documents={overview.initialDocuments} service={service} />
      <NextActionCard nextAction={overview.nextAction} />
    </div>
  )
}

function Moment({ at }: { at: string | null }) {
  return at ? <time dateTime={at}>{formatMoment(at)}</time> : null
}

function CreationDetailsCard({ creation }: { creation: RequestOverview['creation'] }) {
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

function InitiationSummaryCard({ initiation }: { initiation: RequestOverview['initiation'] }) {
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

function TimelineCard({ timeline }: { timeline: RequestOverview['timeline'] }) {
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

function InformationCard({ information }: { information: RequestOverview['informationAtCreation'] }) {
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

function DocumentsCard({ requestId, documents, service }: { requestId: number; documents: InitialDocument[]; service: RequestDetailService }) {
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
    <Panel title={text('title')} icon={<FileText size={18} aria-hidden="true" />}>
      {documents.length === 0 ? (
        <p className="request-overview__empty">{text('none')}</p>
      ) : (
        <FileList label={text('listLabel')}>
          {documents.map((document) => (
            <FileRow
              key={document.id}
              fileName={document.fileName}
              contentType={document.contentType}
              meta={text('meta', { type: document.documentType, size: formatFileSize(document.sizeBytes) })}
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

function NextActionCard({ nextAction }: { nextAction: RequestOverview['nextAction'] }) {
  const { key, params, yourTurn } = nextAction
  const item = (part: 'heading' | 'description', options?: Record<string, unknown>) => dt(`overview.nextAction.items.${key}.${part}`, options)
  const description =
    key === 'examination-scheduled'
      ? params.appointmentDate && params.clinicName
        ? item('description', { date: formatDate(params.appointmentDate), clinic: params.clinicName })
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
    >
      {yourTurn ? (
        <InfoCallout tone="success" icon={<CalendarClock size={18} />}>
          <p>{dt('overview.nextAction.yourTurn')}</p>
        </InfoCallout>
      ) : null}
    </ActionCard>
  )
}
