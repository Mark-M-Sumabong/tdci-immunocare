import { ClipboardList, ExternalLink, FileClock, FileText, History } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { DetailPanel } from '../../../../components/DetailPanel.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { SectionFailed } from '../../../../components/feedback/SectionFailed.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { VerticalTimeline, type TimelineState } from '../../../../components/feedback/VerticalTimeline.tsx'
import { InitialsAvatar } from '../../../../components/layout/EntitySummaryStrip.tsx'
import { FilterTabs } from '../../../../components/navigation/FilterTabs.tsx'
import { appPaths } from '../../../../routes/appRoute.ts'
import { formatMoment } from '../../create/format.ts'
import { dt } from '../../detail/detailText.ts'
import { docText, documentBadge } from '../../detail/documentReviewText.ts'
import { FinalDetailsCard } from '../../detail/finalCards.tsx'
import { ProfileCard, SchedulingCard } from '../../detail/RequestDetailsTab.tsx'
import '../../detail/RequestDetailPage.css'
import { ExaminationResultsCard, ResultsClearanceDetailsCard } from '../../detail/resultsCards.tsx'
import { TimelineCard } from '../../detail/sharedCards.tsx'
import { eventDetail, eventLabel, performerParts } from '../../detail/tabs/audit/auditText.ts'
import { ownerParts, remarkText, rowName, stepBadge } from '../../detail/tabs/processTracking/processTrackingText.ts'
import type { ProcessTrackingRow } from '../../detail/tabs/processTracking/types.ts'
import { followLink } from '../../list/followLink.ts'
import { apiRequestDetailService } from '../../services/requestDetailService.ts'
import { statusTone } from '../../statusConfig.ts'
import type { RequestPreviewService } from '../services/preview.ts'
import { PREVIEW_TABS, type PreviewSection, type PreviewSectionData, type PreviewTab, type RequestPreview, type TrackingItem } from '../types.ts'
import { appointmentText, ht, hubStatusLabel } from './hubText.ts'
import { useKept } from './useKept.ts'

type RequestPreviewPanelProps = {
  /** The row clicked: its number and status show while the preview loads. */
  request: TrackingItem
  service: RequestPreviewService
  onClose: () => void
}

/**
 * The side preview (medical-request-tracking.md, section 4.2): beside the table on wide screens, a drawer on small
 * ones. Read only: it shows the request page's own cards, shorter, and leads to the full page for everything else.
 */
export function RequestPreviewPanel({ request, service, onClose }: RequestPreviewPanelProps) {
  const [tab, setTab] = useState<PreviewTab>('tracking')
  return (
    <DetailPanel
      title={ht('preview.title', { number: request.requestNumber })}
      onClose={onClose}
      closeLabel={ht('preview.close')}
      className="hub__preview print-hidden"
      actions={
        <a className="button button--primary" href={appPaths.request(request.id, 'team')} onClick={(event) => followLink(event, appPaths.request(request.id, 'team'))}>
          <ExternalLink size={16} aria-hidden="true" />
          {ht('preview.openFull')}
        </a>
      }
    >
      {/* Another request starts empty: one request's details never stand under another's number. */}
      <PreviewBody key={request.id} request={request} tab={tab} service={service} onTab={setTab} />
    </DetailPanel>
  )
}

type PreviewBodyProps = { request: TrackingItem; tab: PreviewTab; service: RequestPreviewService; onTab: (tab: PreviewTab) => void }

function PreviewBody({ request, tab, service, onTab }: PreviewBodyProps) {
  // Another tab keeps the header while it loads (and the focus on the tab chosen), but not the last tab's sections.
  const { value, busy, error, retry } = useKept(`${request.id}-${tab}`, (signal) => service.get(request.id, tab, signal))
  const status = value?.header.status ?? request.status
  const clinic = value ? value.header.clinic : request.clinic
  const crew = value?.header.crew
  const appointment = appointmentText(clinic)
  return (
    <>
      <div>
        <StatusBadge label={hubStatusLabel(status)} tone={statusTone(status)} prefix={ht('preview.statusPrefix')} />
      </div>
      <section className="hub__preview-crew" aria-label={ht('preview.crew')}>
        {crew ? <InitialsAvatar initials={crew.initials} size={44} /> : null}
        <div className="hub__stack">
          <span className="hub__strong">{crew?.displayName ?? request.crew.name}</span>
          <span className="hub__muted">{ht('preview.crewId', { code: crew?.employeeNumber ?? request.crew.code })}</span>
          {crew ? <span className="hub__muted">{[crew.position, crew.vesselName].filter(Boolean).join(' · ')}</span> : null}
        </div>
      </section>
      <dl className="hub__preview-facts">
        <dt>{ht('preview.service')}</dt>
        <dd>
          {value?.header.servicePurpose.purpose ?? request.serviceType.name}
          {value && value.header.servicePurpose.services.length > 0 ? <span className="hub__muted"> · {value.header.servicePurpose.services.join(', ')}</span> : null}
        </dd>
        <dt>{ht('preview.clinic')}</dt>
        <dd>
          {clinic?.name ?? ht('table.noClinic')}
          {appointment ? <span className="hub__muted"> · {appointment}</span> : null}
        </dd>
      </dl>
      <FilterTabs
        className="hub__preview-tabs"
        label={ht('preview.tabsLabel')}
        activeId={tab}
        tabs={PREVIEW_TABS.map((id) => ({ id, label: ht(`preview.tabs.${id}`) }))}
        onChange={onTab}
      />
      <div className="hub__preview-sections" aria-busy={busy}>
        {busy ? (
          <p role="status">{ht('preview.loading')}</p>
        ) : error ? (
          <InfoCallout tone="danger">
            <p>{ht('preview.loadFailed', { message: error })}</p>
            <button type="button" className="button button--small" onClick={retry}>
              {ht('preview.retry')}
            </button>
          </InfoCallout>
        ) : value ? (
          <PreviewSections preview={value} />
        ) : null}
      </div>
    </>
  )
}

function PreviewSections({ preview }: { preview: RequestPreview }) {
  return (
    <>
      {/* `outcome` needs no note of its own: the results cards say what is left out. */}
      {preview.restricted === 'audit-trail' ? <p className="hub__muted hub__note">{ht('preview.auditRestricted')}</p> : null}
      {preview.tab === 'results' && preview.sections.length === 0 ? <p className="hub__note">{ht('preview.noResults')}</p> : null}
      {preview.sections.map((section) =>
        section.error ? <SectionFailed key={section.type} message={ht('preview.sectionFailed')} /> : <Section key={section.type} section={section} requestId={preview.header.id} />,
      )}
    </>
  )
}

function Section({ section, requestId }: { section: Extract<PreviewSection, { error?: false }>; requestId: number }): ReactNode {
  switch (section.type) {
    case 'processTrackingDetails':
      return <EventsCard rows={section.data.rows} />
    case 'requestInformation':
      return <ProfileCard profile={section.data} />
    case 'schedulingPreference':
      return <SchedulingCard scheduling={section.data} showRemarks={false} />
    case 'documentStatusList':
      return <DocumentsCard documents={section.data.documents} />
    case 'missingPendingDocuments':
      return <MissingCard rows={section.data.rows} />
    case 'resultsClearanceDetails':
      return <ResultsClearanceDetailsCard requestId={requestId} details={section.data} documents={[]} service={apiRequestDetailService} compact />
    case 'finalDetails':
      return <FinalDetailsCard requestId={requestId} details={section.data} documents={[]} service={apiRequestDetailService} compact />
    case 'examinationResults':
      return <ExaminationResultsCard results={section.data} />
    case 'examinationSummary':
      return <ExaminationResultsCard results={section.data} final />
    case 'activityLog':
      return <ActivityCard {...section.data} />
    case 'requestTimeline':
      return <TimelineCard timeline={section.data.items} />
    default:
      // A section this screen doesn't know yet (a newer server).
      return null
  }
}

const ROW_STATES: Record<ProcessTrackingRow['status'], TimelineState> = {
  Completed: 'completed',
  InProgress: 'current',
  Pending: 'upcoming',
  Skipped: 'upcoming',
  Cancelled: 'stopped',
}

/** What has happened, with its times: Process Tracking's rows as a compact timeline. */
function EventsCard({ rows }: { rows: readonly ProcessTrackingRow[] }) {
  return (
    <Panel title={ht('preview.timeline')} icon={<ClipboardList size={18} aria-hidden="true" />}>
      {rows.length === 0 ? (
        <p className="hub__note">{ht('preview.noEvents')}</p>
      ) : (
        <VerticalTimeline
          label={ht('preview.timeline')}
          stateText={{ completed: '', current: '', upcoming: '', stopped: '' }}
          items={rows.map((row, index) => ({
            id: `${row.key}-${index}`,
            label: rowName(row),
            state: ROW_STATES[row.status],
            sub: row.kind === 'subEvent',
            description: [stepBadge(row.status).label, ownerParts(row.owner).primary, remarkText(row.remark)].filter(Boolean).join(' · '),
            time: row.at ? (row.status === 'InProgress' ? ht('preview.since', { time: formatMoment(row.at) }) : formatMoment(row.at)) : undefined,
          }))}
        />
      )}
    </Panel>
  )
}

function DocumentsCard({ documents }: PreviewSectionData['documentStatusList']) {
  return (
    <Panel title={ht('preview.documents')} icon={<FileText size={18} aria-hidden="true" />}>
      {documents.length === 0 ? (
        <p className="hub__note">{ht('preview.noDocuments')}</p>
      ) : (
        <ul className="hub__preview-list">
          {documents.map((document, index) => (
            <li key={index}>
              <span className="hub__stack">
                <span className="hub__strong">{document.documentType ?? ht('preview.restrictedDocument')}</span>
                <span className="hub__muted">
                  {[dt(`overview.stageDocuments.stage.${document.stage}`), document.uploadedAt ? ht('preview.uploaded', { time: formatMoment(document.uploadedAt) }) : null]
                    .filter(Boolean)
                    .join(' · ')}
                </span>
              </span>
              <StatusBadge {...documentBadge(document.status)} />
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}

function MissingCard({ rows }: PreviewSectionData['missingPendingDocuments']) {
  return (
    <Panel title={ht('preview.missing')} icon={<FileClock size={18} aria-hidden="true" />}>
      {rows.length === 0 ? (
        <p className="hub__note">{ht('preview.noMissing')}</p>
      ) : (
        <ul className="hub__preview-list">
          {rows.map((row, index) => (
            <li key={index}>
              <span className="hub__strong">{row.documentType}</span>
              <StatusBadge label={docText(`missingSection.kind.${row.kind}`)} tone={row.kind === 'Rejected' ? 'danger' : 'warning'} />
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}

function ActivityCard({ items, hasMore }: PreviewSectionData['activityLog']) {
  return (
    <Panel title={ht('preview.activity')} icon={<History size={18} aria-hidden="true" />}>
      {items.length === 0 ? (
        <p className="hub__note">{ht('preview.noActivity')}</p>
      ) : (
        <ol className="hub__preview-list hub__preview-list--stacked">
          {items.map((event) => (
            <li key={event.id}>
              <span className="hub__stack">
                <span className="hub__strong">{eventLabel(event)}</span>
                <span>{eventDetail(event)}</span>
                <span className="hub__muted">{[formatMoment(event.occurredAt), performerParts(event.performedBy).name].join(' · ')}</span>
              </span>
            </li>
          ))}
        </ol>
      )}
      {hasMore ? <p className="hub__muted hub__note">{ht('preview.moreActivity')}</p> : null}
    </Panel>
  )
}
