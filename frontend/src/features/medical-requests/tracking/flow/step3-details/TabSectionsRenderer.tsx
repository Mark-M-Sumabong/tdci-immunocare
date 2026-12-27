import { FileText, Stethoscope } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { SectionFailed } from '../../../../../components/feedback/SectionFailed.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { appPaths, navigate } from '../../../../../routes/appRoute.ts'
import { DocumentsTab } from '../../../detail/DocumentsTab.tsx'
import { ExaminationProgressCard } from '../../../detail/examinationCards.tsx'
import { RequestedScheduleCard } from '../../../detail/overviewCards.tsx'
import { ProfileCard } from '../../../detail/RequestDetailsTab.tsx'
import { ExaminationResultsCard, ResultsClearanceDetailsCard } from '../../../detail/resultsCards.tsx'
import { ClinicScheduleDetailsCard, ScheduledProceduresCard } from '../../../detail/scheduledCards.tsx'
import { TimelineCard } from '../../../detail/sharedCards.tsx'
import { ProcessTrackingDetailsSection } from '../../../detail/tabs/processTracking/sections/ProcessTrackingDetailsSection.tsx'
import '../../../detail/tabs/processTracking/ProcessTrackingTab.css'
import { SlaTab } from '../../../detail/tabs/sla/SlaTab.tsx'
import { useDocumentsTab } from '../../../detail/useRequestDetail.ts'
import { apiRequestDetailService } from '../../../services/requestDetailService.ts'
import type { DocumentsTabSection, RequestDetail } from '../../../types/requestDetail.ts'
import { DocumentStatusList } from '../../hub/DocumentStatusList.tsx'
import { ht } from '../../hub/hubText.ts'
import type { TrackingCardSection, TrackingTabContent } from '../../types.ts'
import { ft } from '../flowText.ts'
import { ActivityLogCard } from '../step2-tracking/ActivityLogCard.tsx'
import { LinkedRequestsCard } from '../step2-tracking/RelatedActionShortcuts.tsx'
import { AssignmentHistoryCard, RequestAnalysisCard } from './detailCards.tsx'
import { columnsOf, sortSections } from './trackingTabs.ts'

type TabSectionsRendererProps = {
  content: TrackingTabContent
  detail: RequestDetail
  /** After a document was uploaded or reviewed: steps 2 to 4 load again. */
  onChanged: () => void
}

/** A tracking tab's sections (decision 6), each drawn by the request page's own component. A failed one says so; the others still show. */
export function TabSectionsRenderer({ content, detail, onChanged }: TabSectionsRendererProps) {
  const { documents, sla, cards } = sortSections(content.sections)
  const { main, side } = columnsOf(cards)
  const card = (section: TrackingCardSection) =>
    section.error ? <SectionFailed key={section.type} message={ht('preview.sectionFailed')} /> : <Card key={section.type} section={section} detail={detail} />
  const hasProcedures = cards.some((section) => PROCEDURES.includes(section.type))
  const procedures =
    !hasProcedures && (content.tab === 'request-details' || content.tab === 'medical-procedures') ? <NoProceduresCard closed={detail.closed === true} /> : null

  return (
    <div className="track__view">
      {content.restricted === 'audit-trail' ? <p className="hub__muted hub__note">{ht('preview.auditRestricted')}</p> : null}
      {documents.length > 0 ? <Documents sections={documents} content={content} detail={detail} onChanged={onChanged} /> : null}
      {sla.length > 0 ? <SlaTab state={{ kind: 'loaded', value: { layout: 'default', sections: sla } }} onRetry={onChanged} /> : null}
      {side.length > 0 ? (
        <div className="request-details">
          <div className="request-details__main">
            {main.map(card)}
            {procedures}
          </div>
          <div className="request-details__side">{side.map(card)}</div>
        </div>
      ) : (
        <>
          {procedures}
          {main.map(card)}
        </>
      )}
    </div>
  )
}

const PROCEDURES: readonly TrackingCardSection['type'][] = ['scheduledProcedures', 'examinationProgress', 'examinationResults', 'examinationSummary']

/** Without a confirmed schedule there is no list of tests yet; a request that ended before has none. */
function NoProceduresCard({ closed }: { closed: boolean }) {
  return (
    <Panel title={ft('details.procedures')} icon={<Stethoscope size={18} aria-hidden="true" />}>
      <p className="hub__note">{ft(closed ? 'details.noProceduresClosed' : 'details.noProcedures')}</p>
    </Panel>
  )
}

function Card({ section, detail }: { section: Extract<TrackingCardSection, { error?: false }>; detail: RequestDetail }): ReactNode {
  switch (section.type) {
    case 'requestInformation':
      return <ProfileCard profile={section.data} />
    case 'requestTimeline':
      return <TimelineCard timeline={section.data.items} />
    case 'documentStatusList':
      return (
        <Panel title={ft('view.documents')} icon={<FileText size={18} aria-hidden="true" />}>
          <DocumentStatusList documents={section.data.documents} />
        </Panel>
      )
    case 'requestedSchedule':
      return <RequestedScheduleCard schedule={section.data} />
    case 'clinicScheduleDetails':
      return <ClinicScheduleDetailsCard schedule={section.data} />
    case 'scheduledProcedures':
      return <ScheduledProceduresCard procedures={section.data.procedures} />
    case 'examinationProgress':
      return <ExaminationProgressCard progress={section.data} />
    case 'examinationResults':
      return <ExaminationResultsCard results={section.data} />
    case 'examinationSummary':
      return <ExaminationResultsCard results={section.data} final />
    case 'resultsClearanceDetails':
      // The certificate is among the uploaded documents.
      return <ResultsClearanceDetailsCard requestId={detail.id} details={section.data} documents={[]} service={apiRequestDetailService} compact />
    case 'processTrackingDetails':
      return <ProcessTrackingDetailsSection data={section.data} />
    case 'activityLog':
      return <ActivityLogCard activity={{ events: section.data.items, steps: null, hasMore: section.data.hasMore }} frame={detail} />
    case 'assignmentHistory':
      return <AssignmentHistoryCard rows={section.data.rows} />
    case 'linkedRequests':
      return section.data.links.length === 0 ? null : <LinkedRequestsCard links={section.data.links} />
    case 'trackingInsight':
      return <RequestAnalysisCard items={section.data.items} />
    default:
      // A section this screen doesn't know yet (a newer server).
      return null
  }
}

type DocumentsProps = TabSectionsRendererProps & { sections: DocumentsTabSection[] }

/** The request page's Documents tab with this tab's sections. Superseded documents come from that page's endpoint. */
function Documents({ sections, content, detail, onChanged }: DocumentsProps) {
  const [history, setHistory] = useState(false)
  const withHistory = useDocumentsTab(detail.id, history, true)
  const types = sections.map((section) => section.type)
  const full = history && withHistory.state.kind === 'loaded' ? withHistory.state.value : null
  const failed = history && withHistory.state.kind !== 'loaded' && withHistory.state.kind !== 'loading'
  return (
    <div className="track__documents">
      {failed ? <SectionFailed message={ft('details.historyFailed')} /> : null}
      <DocumentsTab
        requestId={detail.id}
        requestNumber={detail.requestNumber}
        state={{
          kind: 'loaded',
          value: {
            layout: 'default',
            allowedActions: full?.allowedActions ?? content.allowedActions ?? [],
            sections: full ? full.sections.filter((section) => types.includes(section.type)) : sections,
          },
        }}
        onRetry={onChanged}
        service={apiRequestDetailService}
        history={history}
        onHistoryChange={setHistory}
        stageUpload={detail.allowedActions.includes('upload-document')}
        actions={detail.allowedActions}
        onAction={(action) => navigate(appPaths.trackRequest(detail.id, 'actions', action))}
        onChanged={() => {
          withHistory.refresh()
          onChanged()
        }}
      />
    </div>
  )
}
