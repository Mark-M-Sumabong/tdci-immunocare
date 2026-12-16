import { Briefcase, CalendarClock, CheckCircle2, CircleAlert, ClipboardList, Download, Eye, FileText, Lock, Stethoscope } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { CopyableValue } from '../../../components/feedback/CopyableValue.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { FileTypeIcon } from '../../../components/files/FileList.tsx'
import { KeyValueCard, KeyValueList } from '../../../components/layout/KeyValueCard.tsx'
import '../../../components/files/DocumentTable.css'
import { formatDate, formatMoment, formatTime } from '../create/format.ts'
import { PriorityBadge } from '../PriorityBadge.tsx'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { statusLabel, statusTone } from '../statusConfig.ts'
import type { RequestAction, RequestDetailsTab as RequestDetailsData, SubmittedDocument } from '../types/requestDetail.ts'
import { dt, requestKindLabel, slaLabel, slaTone } from './detailText.ts'
import { Moment, NextActionCard, TimelineCard } from './sharedCards.tsx'
import { useDocumentViewer } from './useDocumentViewer.tsx'
import type { LoadState } from './useRequestDetail.ts'

type RequestDetailsTabProps = {
  requestId: number
  state: LoadState<RequestDetailsData>
  onRetry: () => void
  service: RequestDetailService
  /** The viewer's allowed actions (from the frame), for the Next Action card. */
  actions: RequestAction[]
  onAction: (action: RequestAction) => void
  onCreateRequest?: () => void
}

const text = (key: string, options?: Record<string, unknown>) => dt(`requestDetails.${key}`, options)

/**
 * The Request Details tab (docs/architecture/medical-request-details-tab.md): five panels on the left, the Overview's
 * timeline and Next Action on the right, everything as the API worked it out. One column on narrow screens.
 */
export function RequestDetailsTab({ requestId, state, onRetry, service, actions, onAction, onCreateRequest }: RequestDetailsTabProps) {
  if (state.kind === 'loading') {
    return (
      <p className="request-detail__status" role="status">
        {text('loading')}
      </p>
    )
  }
  if (state.kind !== 'loaded') {
    const message =
      state.kind === 'not-found'
        ? dt('problems.notFound')
        : state.kind === 'forbidden'
          ? dt('problems.forbidden')
          : text('loadFailed', { message: state.message })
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

  const details = state.value
  return (
    <div className="request-details" aria-label={text('columnsLabel')} role="group">
      <div className="request-details__main">
        <ProfileCard profile={details.profile} />
        <CrewCard crew={details.crew} />
        <RequirementCard requirement={details.requirement} />
        <SchedulingCard scheduling={details.scheduling} />
        <DocumentsPanel requestId={requestId} service={service} documents={details.documents} submission={details.submission} />
      </div>
      <div className="request-details__side">
        <TimelineCard timeline={details.timeline} />
        <NextActionCard nextAction={details.nextAction} actions={actions} onAction={onAction} onCreateRequest={onCreateRequest} />
      </div>
    </div>
  )
}

function ProfileCard({ profile }: { profile: RequestDetailsData['profile'] }) {
  const label = (key: string) => text(`profile.${key}`)
  return (
    <KeyValueCard
      title={label('title')}
      titleIcon={<ClipboardList size={18} aria-hidden="true" />}
      className="request-details__two-column"
      rows={[
        {
          id: 'request-id',
          label: label('requestId'),
          value: (
            <CopyableValue
              value={profile.requestNumber}
              copyLabel={text('profile.copy', { number: profile.requestNumber })}
              copiedLabel={label('copied')}
              failedLabel={dt('copyFailed')}
            />
          ),
        },
        { id: 'request-type', label: label('requestType'), value: requestKindLabel(profile.requestType.kind, profile.requestType.otherText) },
        { id: 'services', label: label('services'), value: profile.services.join(', ') },
        { id: 'purpose', label: label('purpose'), value: profile.purpose },
        { id: 'status', label: label('status'), value: <StatusBadge label={statusLabel(profile.status)} tone={statusTone(profile.status)} /> },
        { id: 'requested-on', label: label('requestedOn'), value: profile.requestedAt ? <Moment at={profile.requestedAt} /> : null },
        { id: 'requested-by', label: label('requestedBy'), value: profile.requestedBy },
        { id: 'priority', label: label('priority'), value: <PriorityBadge priority={profile.priority} /> },
        {
          id: 'target',
          label: label('targetCompletion'),
          value: `${formatDate(profile.targetCompletion.date)} ${dt('summary.workingDays', { count: profile.targetCompletion.workingDays })}`,
        },
        { id: 'sla', label: label('slaStatus'), value: <StatusBadge label={slaLabel(profile.slaStatus)} tone={slaTone(profile.slaStatus)} /> },
      ]}
    />
  )
}

function CrewCard({ crew }: { crew: RequestDetailsData['crew'] }) {
  const label = (key: string) => text(`crew.${key}`)
  const deployment = crew.deployment
  return (
    <KeyValueCard
      title={label('title')}
      titleIcon={<Briefcase size={18} aria-hidden="true" />}
      className="request-details__two-column"
      rows={[
        { id: 'name', label: label('name'), value: crew.displayName },
        { id: 'crew-id', label: label('crewId'), value: crew.employeeNumber },
        { id: 'position', label: label('position'), value: crew.position },
        { id: 'company', label: label('company'), value: crew.company },
        { id: 'vessel', label: label('vessel'), value: deployment?.vesselName ?? label('noDeployment') },
        { id: 'joining', label: label('joiningDate'), value: deployment ? formatDate(deployment.joiningDate) : null },
        { id: 'deployment-status', label: label('deploymentStatus'), value: deployment?.status ? label(`deployment.${deployment.status}`) : null },
        {
          id: 'employment',
          label: label('employmentStatus'),
          value: <StatusBadge label={label(`employment.${crew.employment}`)} tone={crew.employment === 'Active' ? 'success' : 'neutral'} />,
        },
      ]}
    />
  )
}

function RequirementCard({ requirement }: { requirement: RequestDetailsData['requirement'] }) {
  const label = (key: string) => text(`requirement.${key}`)
  return (
    <Panel title={label('title')} icon={<Stethoscope size={18} aria-hidden="true" />}>
      <div className="request-details__stack">
        <KeyValueList
          rows={[
            { id: 'examination-type', label: label('examinationType'), value: requirement.examinationType },
            { id: 'services', label: label('services'), value: requirement.services.join(', ') },
          ]}
        />
        <div>
          <h4 className="request-details__subheading">{label('components')}</h4>
          {requirement.components.length > 0 ? (
            <ul className="request-details__components" aria-label={label('componentsLabel')}>
              {requirement.components.map((component, index) => (
                <li key={`${component.name}-${index}`} className="request-details__component">
                  {/* Q5: the check means "included in the request", never "done". */}
                  <CheckCircle2 className="request-details__check" size={16} aria-hidden="true" />
                  <span>
                    {component.name}
                    {component.conditional ? <span className="request-details__muted"> {label('ifRequired')}</span> : null}
                    <span className="visually-hidden"> ({label('included')})</span>
                  </span>
                </li>
              ))}
            </ul>
          ) : null}
          <p className="request-details__note">{text(`requirement.source.${requirement.componentsSource}`)}</p>
        </div>
      </div>
    </Panel>
  )
}

function SchedulingCard({ scheduling }: { scheduling: RequestDetailsData['scheduling'] }) {
  const label = (key: string, options?: Record<string, unknown>) => text(`scheduling.${key}`, options)
  const { callout } = scheduling
  const calloutText =
    callout.key === 'confirmed' && callout.confirmedAt
      ? callout.referenceNumber
        ? label('callout.confirmed', { date: formatMoment(callout.confirmedAt), reference: callout.referenceNumber })
        : label('callout.confirmedNoReference', { date: formatMoment(callout.confirmedAt) })
      : label(`callout.${callout.key === 'confirmed' ? 'awaiting-confirmation' : callout.key}`)
  const clinic = scheduling.clinic
  return (
    <Panel title={label('title')} icon={<CalendarClock size={18} aria-hidden="true" />}>
      <div className="request-details__stack">
        <KeyValueList
          rows={[
            {
              id: 'clinic',
              label: label('clinic'),
              value: clinic ? [clinic.name, clinic.city].filter(Boolean).join(', ') : label('noClinic'),
            },
            { id: 'date', label: label('date'), value: scheduling.date ? formatDate(scheduling.date) : null },
            { id: 'time', label: label('time'), value: scheduling.startTime ? formatTime(scheduling.startTime) : null },
            {
              id: 'remarks',
              label: label('remarks'),
              value: scheduling.remarks ? <span className="request-details__remarks">{scheduling.remarks}</span> : null,
            },
          ]}
        />
        <InfoCallout tone={callout.key === 'confirmed' ? 'success' : 'info'}>
          <p>{calloutText}</p>
        </InfoCallout>
      </div>
    </Panel>
  )
}

/** "PDF", "JPEG", "PNG"… from the file's type; the subtype when there is no better name. */
function fileTypeLabel(contentType: string): string {
  if (contentType === 'application/pdf') {
    return 'PDF'
  }
  const subtype = contentType.split('/')[1] ?? contentType
  return subtype.replace(/^x-/, '').toUpperCase()
}

type DocumentsPanelProps = {
  requestId: number
  service: RequestDetailService
  documents: SubmittedDocument[]
  submission: RequestDetailsData['submission']
}

/**
 * The documents attached at submission, as a table (Q6: no Status column), and the Submission Summary. View and
 * Download go through the audited content endpoint; a restricted document has neither.
 */
function DocumentsPanel({ requestId, service, documents, submission }: DocumentsPanelProps) {
  const label = (key: string, options?: Record<string, unknown>) => text(`documents.${key}`, options)
  const viewer = useDocumentViewer(requestId, service)
  return (
    <Panel title={label('title')} icon={<FileText size={18} aria-hidden="true" />} className="request-details__documents">
      <div className="request-details__documents-body">
        {documents.length === 0 ? (
          <p className="request-overview__empty">{label('none')}</p>
        ) : (
          <div className="document-table-wrap">
            <table className="document-table request-details__table">
              <caption className="visually-hidden">{label('tableLabel')}</caption>
              <thead>
                <tr>
                  <th scope="col">{label('number')}</th>
                  <th scope="col">{label('name')}</th>
                  <th scope="col">{label('fileType')}</th>
                  <th scope="col">{label('uploadedBy')}</th>
                  <th scope="col">{label('uploadDate')}</th>
                  <th scope="col" className="document-table__action-head print-hidden">
                    {label('actions')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {documents.map((document, index) => (
                  <tr key={document.restricted ? `restricted-${index}` : document.id}>
                    <td data-label={label('number')}>{index + 1}</td>
                    <th scope="row" className="document-table__document">
                      <span className="document-table__file">
                        {document.restricted ? (
                          <Lock className="file-row__type" size={20} aria-hidden="true" />
                        ) : (
                          <FileTypeIcon contentType={document.contentType} />
                        )}
                        <span className="document-table__text">
                          <span className="document-table__name">{document.restricted ? label('restricted') : document.fileName}</span>
                          <span className="document-table__detail">
                            {document.restricted ? `${document.documentType} · ${label('restrictedHint')}` : document.documentType}
                          </span>
                        </span>
                      </span>
                    </th>
                    <td data-label={label('fileType')}>{document.restricted ? label('unknownUser') : fileTypeLabel(document.contentType)}</td>
                    <td data-label={label('uploadedBy')}>{document.uploadedBy ?? label('unknownUser')}</td>
                    <td data-label={label('uploadDate')}>
                      <Moment at={document.uploadedAt} />
                    </td>
                    <td data-label={label('actions')} className="print-hidden">
                      {document.restricted ? null : (
                        <div className="document-table__actions">
                          <button
                            type="button"
                            className="button button--small"
                            onClick={() => viewer.view(document)}
                            aria-label={label('view', { name: document.fileName })}
                          >
                            <Eye size={14} aria-hidden="true" />
                            {dt('overview.documents.viewShort')}
                          </button>
                          <button
                            type="button"
                            className="button button--small"
                            onClick={() => void viewer.download(document)}
                            aria-label={label('download', { name: document.fileName })}
                          >
                            <Download size={14} aria-hidden="true" />
                            {dt('overview.documents.downloadShort')}
                          </button>
                        </div>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {viewer.downloadError ? (
          <p className="request-overview__error" role="alert">
            {viewer.downloadError}
          </p>
        ) : null}
        <section className="request-details__submission" aria-label={label('summaryTitle')}>
          <h4 className="request-details__subheading">{label('summaryTitle')}</h4>
          <KeyValueList
            rows={[
              { id: 'submitted-by', label: label('submittedBy'), value: submission.submittedBy },
              { id: 'submitted-on', label: label('submittedOn'), value: submission.submittedAt ? <Moment at={submission.submittedAt} /> : null },
              { id: 'total', label: label('totalDocuments'), value: String(submission.totalDocuments) },
            ]}
          />
        </section>
      </div>
      {viewer.dialog}
    </Panel>
  )
}
