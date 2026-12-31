import { CircleAlert } from 'lucide-react'
import { formatFileSize } from '../../../components/files/fileSize.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { isRestrictedDocument } from '../types/requestDetail.ts'
import type { OverviewSection, ReadableStageDocument, RequestAction, RequestOverview } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'
import { ExaminationProgressCard } from './examinationCards.tsx'
import { FinalDetailsCard } from './finalCards.tsx'
import { ExaminationResultsCard, ResultsClearanceDetailsCard } from './resultsCards.tsx'
import { ClinicScheduleDetailsCard, ScheduledProceduresCard, StageDocumentsCard } from './scheduledCards.tsx'
import { NextActionCard, TimelineCard } from './sharedCards.tsx'
import type { LoadState } from './useRequestDetail.ts'
import {
  ApprovalDetailsCard,
  CancellationDetailsCard,
  CreationDetailsCard,
  DocumentsCard,
  InformationCard,
  InitiationSummaryCard,
  RejectionDetailsCard,
  RequestedScheduleCard,
  SlaTurnaroundCard,
} from './overviewCards.tsx'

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
  /** Starts a deployment clearance for the crew member; left out for those who can't. */
  onCreateClearance?: () => void
  /** Opens the Cancel page, which keeps a cancelled request's summary. */
  onOpenCancellation?: () => void
}

/**
 * The Overview tab (medical-request-detail.md, sections 3.2 and 9): the status's layout, one card per section, in
 * the API's order, everything as the API worked it out.
 */
export function OverviewTab({ requestId, state, onRetry, service, actions, onAction, onCreateRequest, onCreateClearance, onOpenCancellation }: OverviewTabProps) {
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
          onCreateClearance={onCreateClearance}
          onOpenCancellation={onOpenCancellation}
        />
      ))}
    </div>
  )
}

type SectionCardProps = Pick<OverviewTabProps, 'requestId' | 'service' | 'actions' | 'onAction' | 'onCreateRequest' | 'onCreateClearance' | 'onOpenCancellation'> & {
  section: OverviewSection
  documents: ReadableStageDocument[]
}

/** The section registry: each section type and its card. */
function SectionCard({ section, documents, requestId, service, actions, onAction, onCreateRequest, onCreateClearance, onOpenCancellation }: SectionCardProps) {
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
      return <NextActionCard nextAction={section.data} actions={actions} onAction={onAction} onCreateRequest={onCreateRequest} onCreateClearance={onCreateClearance} />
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
