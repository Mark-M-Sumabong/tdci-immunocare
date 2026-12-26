import { Briefcase, CalendarClock, CheckCircle2, CircleAlert, ClipboardList, FileText, Stethoscope } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { CopyableValue } from '../../../components/feedback/CopyableValue.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { KeyValueCard, KeyValueList } from '../../../components/layout/KeyValueCard.tsx'
import { formatDate, formatMoment, formatTime } from '../create/format.ts'
import { PriorityBadge } from '../PriorityBadge.tsx'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { statusLabel, statusTone } from '../statusConfig.ts'
import type { RequestAction, RequestDetailsTab as RequestDetailsData, SubmittedDocument } from '../types/requestDetail.ts'
import { dt, requestKindLabel, slaLabel, slaTone } from './detailText.ts'
import { DocumentRowsTable } from './DocumentRowsTable.tsx'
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

/** Also in the Team Requests preview (medical-request-tracking.md, section 4.2). */
export function ProfileCard({ profile }: { profile: RequestDetailsData['profile'] }) {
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

/** Also in the Team Requests preview, whose server leaves the remarks out: `showRemarks` then leaves out their row. */
export function SchedulingCard({ scheduling, showRemarks = true }: { scheduling: RequestDetailsData['scheduling']; showRemarks?: boolean }) {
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
            ...(showRemarks
              ? [
                  {
                    id: 'remarks',
                    label: label('remarks'),
                    value: scheduling.remarks ? <span className="request-details__remarks">{scheduling.remarks}</span> : null,
                  },
                ]
              : []),
          ]}
        />
        <InfoCallout tone={callout.key === 'confirmed' ? 'success' : 'info'}>
          <p>{calloutText}</p>
        </InfoCallout>
      </div>
    </Panel>
  )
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
          <DocumentRowsTable
            caption={label('tableLabel')}
            className="request-details__table"
            groups={[{ id: 'submission', rows: documents }]}
            columns={{ number: true, fileType: true }}
            labels={{
              number: label('number'),
              name: label('name'),
              fileType: label('fileType'),
              size: '',
              uploadedBy: label('uploadedBy'),
              uploadDate: label('uploadDate'),
              actions: label('actions'),
              restricted: label('restricted'),
              restrictedHint: label('restrictedHint'),
              empty: label('unknownUser'),
              view: (name) => label('view', { name }),
              download: (name) => label('download', { name }),
            }}
            onView={(document) => viewer.view(document)}
            onDownload={(document) => void viewer.download(document)}
          />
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
