import { BadgeCheck, CalendarCheck, CheckCircle2, ClipboardList, Download, Eye, FileText, Info, ListChecks, Timer, XCircle } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { DeltaIndicator } from '../../../components/feedback/DeltaIndicator.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { FileList, FileRow } from '../../../components/files/FileList.tsx'
import { KeyValueCard } from '../../../components/layout/KeyValueCard.tsx'
import { formatDate, formatTime } from '../create/format.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type {
  ApprovalDetails,
  CancellationDetails,
  CreationDetails,
  InformationAtCreation,
  InitialDocument,
  InitiationSummary,
  RejectionDetails,
  RequestedSchedule,
  SlaTurnaround,
} from '../types/requestDetail.ts'
import { statusLabel } from '../statusConfig.ts'
import { approverText, coverageLabel, dt, formatDays, remainingText, requestKindLabel, slaFinalText, slaLabel, slaTone } from './detailText.ts'
import { PriorityBadge } from '../PriorityBadge.tsx'
import { Moment } from './sharedCards.tsx'
import { useDocumentViewer } from './useDocumentViewer.tsx'

// The Overview's own cards (medical-request-detail.md, section 9.3), also used by the action pages and the tracking flow.

/** An instant as a value, or null (so a key-value row shows its placeholder). */
function moment(at: string | null) {
  return at ? <Moment at={at} /> : null
}

export function CreationDetailsCard({ creation }: { creation: CreationDetails }) {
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

export function InitiationSummaryCard({ initiation }: { initiation: InitiationSummary }) {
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

export function InformationCard({ information }: { information: InformationAtCreation }) {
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
export function DocumentsCard<T extends InitialDocument>({ requestId, documents, service, texts, meta }: DocumentsCardProps<T>) {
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

export function ApprovalDetailsCard({ approval }: { approval: ApprovalDetails }) {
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

export function RequestedScheduleCard({ schedule }: { schedule: RequestedSchedule }) {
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

export function RejectionDetailsCard({ rejection }: { rejection: RejectionDetails }) {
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
