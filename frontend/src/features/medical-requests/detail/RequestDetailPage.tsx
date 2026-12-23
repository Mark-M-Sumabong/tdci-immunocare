import { useEffect, useState } from 'react'
import { flushSync } from 'react-dom'
import {
  ArrowLeft,
  CalendarCheck,
  CalendarClock,
  CalendarDays,
  Check,
  CircleAlert,
  ClipboardCheck,
  Download,
  FileCheck,
  FileText,
  Gauge,
  ListChecks,
  Hourglass,
  Pencil,
  Printer,
  Send,
  Ship,
  Stethoscope,
  TriangleAlert,
  Upload,
  UserCheck,
  X,
  XCircle,
} from 'lucide-react'
import { Dialog } from '../../../components/Dialog.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { CopyableValue } from '../../../components/feedback/CopyableValue.tsx'
import { ErrorBoundary } from '../../../components/feedback/ErrorBoundary.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { SuccessBanner } from '../../../components/feedback/SuccessBanner.tsx'
import { EntitySummaryStrip, InitialsAvatar, type SummaryItem } from '../../../components/layout/EntitySummaryStrip.tsx'
import { PageHeader } from '../../../components/layout/PageHeader.tsx'
import { HorizontalWorkflowTracker, type WorkflowStep } from '../../../components/navigation/HorizontalWorkflowTracker.tsx'
import { RoutedTabs } from '../../../components/navigation/RoutedTabs.tsx'
import { Permission, hasPermission } from '../../../auth/permissions.ts'
import { useSession } from '../../../auth/sessionContext.ts'
import { appPaths, navigate, type RequestOrigin } from '../../../routes/appRoute.ts'
import { listAddress } from '../../../routes/listReturn.ts'
import { formatDate, formatMoment } from '../create/format.ts'
import { apiRequestDetailService, type RequestDetailService } from '../services/requestDetailService.ts'
import { clearanceLabel, clearanceTone, finalStatusOf, finalStatusTone, statusLabel, statusTone } from '../statusConfig.ts'
import {
  REQUEST_ACTION_ORDER,
  isDraftReference,
  isRequestTab,
  isRestrictedDocument,
  type ClinicScheduleDetails,
  type DecisionResult,
  type EditedField,
  type ExaminationAction,
  type ExaminationProgress,
  type RequestAction,
  type RequestDecision,
  type RequestDetail,
  type RequestTabId,
  type ReadableStageDocument,
  type StageDocumentUploaded,
} from '../types/requestDetail.ts'
import { CancelDialog } from './CancelDialog.tsx'
import { CheckInDialog } from './CheckInDialog.tsx'
import { ConfirmScheduleDialog } from './ConfirmScheduleDialog.tsx'
import { DecisionDialog } from './DecisionDialog.tsx'
import { DocumentsTab } from './DocumentsTab.tsx'
import { EditDialog } from './EditDialog.tsx'
import { FinalizeDialog } from './FinalizeDialog.tsx'
import { dt, milestoneLabel, remainingText, slaFinalText, slaLabel, slaTone } from './detailText.ts'
import { FOOTER_PDF_BUTTONS } from './footerPdf.ts'
import { OverviewTab } from './OverviewTab.tsx'
import { RequestDetailsTab } from './RequestDetailsTab.tsx'
import { ProcessTrackingTab } from './tabs/processTracking/ProcessTrackingTab.tsx'
import { apiProcessTrackingService, type ProcessTrackingService } from './tabs/processTracking/services/processTrackingService.ts'
import { useProcessTracking } from './tabs/processTracking/useProcessTracking.ts'
import { CostTab } from './tabs/cost/CostTab.tsx'
import { apiCostService, type CostService } from './tabs/cost/services/costService.ts'
import { useCostCoverage } from './tabs/cost/useCostCoverage.ts'
import { SlaTab } from './tabs/sla/SlaTab.tsx'
import { apiSlaService, type SlaService } from './tabs/sla/services/slaService.ts'
import { useSla } from './tabs/sla/useSla.ts'
import { AuditTrailTab } from './tabs/audit/AuditTrailTab.tsx'
import { apiAuditServices, type AuditServices } from './tabs/audit/services/index.ts'
import { NotesCommunicationTab } from './tabs/communication/NotesCommunicationTab.tsx'
import { apiCommunicationServices, type CommunicationServices } from './tabs/communication/services/index.ts'
import { RecordResultsDialog } from './RecordResultsDialog.tsx'
import { RescheduleDialog } from './RescheduleDialog.tsx'
import { UpdateProgressDialog } from './UpdateProgressDialog.tsx'
import { UploadDocumentDialog } from './UploadDocumentDialog.tsx'
import { useDocumentsTab, useRequestDetailsTab, useRequestFrame, useRequestOverview } from './useRequestDetail.ts'
import './RequestDetailPage.css'

type RequestDetailPageProps = {
  id: number
  /** The address's tab segment as written; null for the Overview address. */
  tab: string | null
  /** Opened from the approvals queue: the breadcrumb and Back to List lead back to it (A6). Null: My Requests. */
  from?: RequestOrigin | null
  /** The request is still the caller's draft: open it in the wizard instead. */
  onOpenDraft: (draftId: number) => void
  /** Opens Create Medical Request, for a follow-up after Pending Further Evaluation (R12). */
  onCreateRequest?: () => void
  /** Defaults to the real API. */
  service?: RequestDetailService
  /** The Process Tracking tab's data; defaults to the real API. */
  processTrackingService?: ProcessTrackingService
  /** The SLA & Performance tab's data; defaults to the real API. */
  slaService?: SlaService
  /** The Cost & Coverage tab's data; defaults to the real API. */
  costService?: CostService
  /** The Audit Trail tab's data; defaults to the real API. */
  auditServices?: AuditServices
  /** The Notes & Communication tab's data; defaults to the real API. */
  communicationServices?: CommunicationServices
}

/**
 * `/medical-requests/{id}[/{tab}]`: the Request Full Details page (docs/architecture/medical-request-detail.md).
 * The frame (header, summary, tracker, tabs) loads once per page load, since each load is access-logged; switching
 * tabs only changes the address. Every tab has content: Overview, Request Details, Documents, Process Tracking,
 * SLA & Performance, Cost & Coverage, Notes & Communication and Audit Trail.
 */
export function RequestDetailPage({
  id,
  tab,
  from = null,
  onOpenDraft,
  onCreateRequest,
  service = apiRequestDetailService,
  processTrackingService = apiProcessTrackingService,
  slaService = apiSlaService,
  costService = apiCostService,
  auditServices = apiAuditServices,
  communicationServices = apiCommunicationServices,
}: RequestDetailPageProps) {
  const { user } = useSession()
  const frame = useRequestFrame(id, service)
  const detail = frame.state.kind === 'loaded' && !isDraftReference(frame.state.value) ? frame.state.value : null
  const draftId = frame.state.kind === 'loaded' && isDraftReference(frame.state.value) ? frame.state.value.id : null

  // A tab the viewer doesn't get (or one that doesn't exist) opens Overview, with the address corrected; an explicit
  // "/overview" becomes the request's own address.
  const requestedTab = tab !== null && isRequestTab(tab) ? tab : null
  const activeTab: RequestTabId = detail && requestedTab && detail.visibleTabs.includes(requestedTab) ? requestedTab : 'overview'
  const needsCorrection = detail !== null && tab !== null && (activeTab === 'overview' || tab !== activeTab)
  useEffect(() => {
    if (needsCorrection) {
      navigate(appPaths.request(id, from), { replace: true })
    }
  }, [needsCorrection, id, from])

  useEffect(() => {
    if (draftId !== null) {
      onOpenDraft(draftId)
    }
  }, [draftId, onOpenDraft])

  const overview = useRequestOverview(id, detail !== null && activeTab === 'overview', service)
  const requestDetails = useRequestDetailsTab(id, detail !== null && activeTab === 'request-details', service)
  // Show history on the Documents tab: superseded documents are listed too (D5).
  const [documentsHistory, setDocumentsHistory] = useState(false)
  const documentsTab = useDocumentsTab(id, detail !== null && activeTab === 'documents', documentsHistory, service)
  // Process Tracking also refreshes when the user comes back to the window (D8).
  const processTracking = useProcessTracking(id, detail !== null && activeTab === 'process-tracking', processTrackingService)
  // SLA & Performance refreshes the same way (S8).
  const slaTab = useSla(id, detail !== null && activeTab === 'sla', slaService)
  // Cost & Coverage: only with medical-requests.view-cost (the server leaves the tab out otherwise); no reload on focus.
  const costTab = useCostCoverage(id, detail !== null && activeTab === 'cost-coverage', costService)
  // Audit Trail: only with ViewAuditTrail (the server leaves the tab out otherwise). The tab loads its own data while it
  // is open, so its filters come from the address each time; a reload after an action raises this key.
  const [auditRefresh, setAuditRefresh] = useState(0)
  const [comingSoon, setComingSoon] = useState<RequestAction | null>(null)
  const [deciding, setDeciding] = useState<RequestDecision | null>(null)
  const [scheduling, setScheduling] = useState<SchedulingDialog | null>(null)
  const [examining, setExamining] = useState<ExaminationAction | null>(null)
  const [recording, setRecording] = useState(false)
  const [finalizing, setFinalizing] = useState(false)
  const [cancelling, setCancelling] = useState(false)
  const [editing, setEditing] = useState(false)
  // Upload Document opened from the Finalize dialog's checklist: the type to choose, and Finalize opens again after.
  const [uploadFor, setUploadFor] = useState<string | null>(null)
  const [done, setDone] = useState<Done | null>(null)

  // Every action opens its dialog (Escalate is never offered, medical-request-actions.md X1). Check In, Update
  // Progress and Record Results need the Overview's schedule, procedures or documents, so from another tab they open
  // the Overview first and the dialog once it has loaded.
  const selectAction = (action: RequestAction) => {
    switch (action) {
      case 'approve':
      case 'reject':
        setDeciding(action)
        break
      case 'confirm-schedule':
      case 'reschedule':
      case 'upload-document':
        setScheduling(action)
        break
      case 'check-in':
      case 'update-progress':
        if (activeTab !== 'overview') {
          navigate(appPaths.request(id, from))
        }
        setExamining(action)
        break
      case 'record-results':
        // Needs the Overview's documents and check-in, as Check In does.
        if (activeTab !== 'overview') {
          navigate(appPaths.request(id, from))
        }
        setRecording(true)
        break
      case 'cancel':
        setCancelling(true)
        break
      case 'edit':
        setEditing(true)
        break
      case 'finalize':
        // Needs the Overview's Valid Until for the summary, as Record Results needs its documents.
        if (activeTab !== 'overview') {
          navigate(appPaths.request(id, from))
        }
        setFinalizing(true)
        break
      default:
        setComingSoon(action)
    }
  }
  // After a decision (or a conflict) the frame and the tabs load again, keeping the page on screen meanwhile. A tab
  // that isn't open loads its new data when it is opened.
  const reload = () => {
    frame.refresh()
    overview.refresh()
    requestDetails.refresh()
    documentsTab.refresh()
    processTracking.refresh()
    slaTab.refresh()
    costTab.refresh()
    setAuditRefresh((key) => key + 1)
  }
  const finish = (next: Done) => {
    setDeciding(null)
    setScheduling(null)
    setExamining(null)
    setRecording(false)
    setFinalizing(false)
    setCancelling(false)
    setEditing(false)
    setUploadFor(null)
    setDone(next)
    reload()
  }
  // From the Finalize checklist: upload the missing type, then back to Finalize, which reads the checklist again.
  const uploadMissing = (documentTypeCode: string) => {
    setFinalizing(false)
    setUploadFor(documentTypeCode)
    setScheduling('upload-document')
  }
  const backToFinalize = () => {
    setScheduling(null)
    setUploadFor(null)
    reload()
    setFinalizing(true)
  }
  const onDecided = (result: DecisionResult) => finish({ kind: result.status === 'Rejected' ? 'rejected' : 'approved' })
  // The uploads a confirmation can be linked to: this request's clinic-scheduling documents, as the Overview shows them.
  const confirmations: ReadableStageDocument[] =
    overview.state.kind === 'loaded'
      ? overview.state.value.sections.flatMap((section) =>
          section.type === 'stageDocuments'
            ? section.data.documents.filter(
                (document): document is ReadableStageDocument => !isRestrictedDocument(document) && document.stage === 'clinic-scheduling',
              )
            : [],
        )
      : []
  // What Check In and Update Progress work from: the Overview's appointment and procedures.
  const loadedSections = overview.state.kind === 'loaded' ? overview.state.value.sections : []
  const schedule: ClinicScheduleDetails | null =
    loadedSections.flatMap((section) => (section.type === 'clinicScheduleDetails' ? [section.data] : []))[0] ?? null
  const progress: ExaminationProgress | null =
    loadedSections.flatMap((section) => (section.type === 'examinationProgress' ? [section.data] : []))[0] ?? null
  // What Record Results chooses the final documents from: every document the viewer can open, at any stage.
  const stageDocuments = loadedSections.flatMap((section) => (section.type === 'stageDocuments' ? section.data.documents : []))
  const readableDocuments = stageDocuments.filter((document): document is ReadableStageDocument => !isRestrictedDocument(document))
  // What Finalize shows as Valid Until: the Results & Clearance card's, when the viewer may see it.
  const validUntil =
    loadedSections.flatMap((section) => (section.type === 'resultsClearanceDetails' && section.data.validUntil ? [section.data.validUntil] : []))[0] ??
    null
  const printedAt = usePrintTime()
  const pdfButton = FOOTER_PDF_BUTTONS[activeTab]

  // A finalized request: "My Requests / Fit-to-Work / Final" (F10). Opened from the queue: "Approvals / …" (A6).
  const backTo = listAddress(from === 'approvals' ? 'approvals' : 'my-requests')
  const breadcrumbs = [
    from === 'approvals'
      ? { id: 'approvals', label: dt('breadcrumbs.approvals'), href: backTo }
      : { id: 'my-requests', label: dt('breadcrumbs.myRequests'), href: backTo },
    { id: 'current', label: detail && isFinalized(detail) ? dt('breadcrumbs.final') : dt('breadcrumbs.current') },
  ]

  return (
    <div className="request-detail">
      <PageHeader
        title={dt('title')}
        icon={<FileText size={22} />}
        breadcrumbs={breadcrumbs}
        breadcrumbLabel={dt('breadcrumbLabel')}
        onNavigate={(href) => navigate(href)}
        meta={detail ? <HeaderMeta detail={detail} /> : null}
        readOnly={detail?.closed ? { label: dt('closed.label'), description: dt('closed.description') } : undefined}
        actions={detail && detail.allowedActions.length > 0 ? <HeaderActions actions={detail.allowedActions} onSelect={selectAction} /> : null}
      />

      {detail ? (
        <p className="print-only request-detail__printed">{dt('printed', { time: formatMoment(printedAt) })}</p>
      ) : null}

      {frame.state.kind === 'loading' || draftId !== null ? (
        <p className="request-detail__status" role="status">
          {draftId !== null ? dt('openingDraft') : dt('loading')}
        </p>
      ) : frame.state.kind !== 'loaded' ? (
        <div className="request-detail__problem" role="alert">
          <CircleAlert size={18} aria-hidden="true" />
          <p>
            {frame.state.kind === 'not-found'
              ? dt('problems.notFound')
              : frame.state.kind === 'forbidden'
                ? dt('problems.forbidden')
                : dt('problems.loadFailed', { message: frame.state.message })}
          </p>
          {frame.state.kind === 'error' ? (
            <button type="button" className="button button--small" onClick={frame.retry}>
              {dt('problems.retry')}
            </button>
          ) : null}
        </div>
      ) : detail ? (
        <>
          {done ? (
            <div className="print-hidden">
              <SuccessBanner title={doneText(done, 'title')} message={doneText(done, 'message')} />
            </div>
          ) : null}
          <RequestSummary detail={detail} />
          <RoutedTabs
            label={dt('tabs.label')}
            activeId={activeTab}
            tabs={detail.visibleTabs.map((tabId) => ({ id: tabId, label: dt(`tabs.${tabId}`), href: appPaths.requestTab(id, tabId, from) }))}
            onNavigate={(href) => navigate(href)}
          />
          <h2 className="print-only request-detail__print-heading">{dt(`tabs.${activeTab}`)}</h2>
          {/* One tab failing to render keeps the header, summary and other tabs usable; switching tabs clears it. */}
          <ErrorBoundary scope="section" resetKey={activeTab}>
            {activeTab === 'overview' ? (
              <OverviewTab
                requestId={id}
                state={overview.state}
                onRetry={overview.retry}
                service={service}
                actions={detail.allowedActions}
                onAction={selectAction}
                onCreateRequest={onCreateRequest}
              />
            ) : activeTab === 'request-details' ? (
              <RequestDetailsTab
                requestId={id}
                state={requestDetails.state}
                onRetry={requestDetails.retry}
                service={service}
                actions={detail.allowedActions}
                onAction={selectAction}
                onCreateRequest={onCreateRequest}
              />
            ) : activeTab === 'documents' ? (
              <DocumentsTab
                requestId={id}
                requestNumber={detail.requestNumber}
                state={documentsTab.state}
                onRetry={documentsTab.retry}
                service={service}
                history={documentsHistory}
                onHistoryChange={setDocumentsHistory}
                stageUpload={detail.allowedActions.includes('upload-document')}
                actions={detail.allowedActions}
                onAction={selectAction}
                onCreateRequest={onCreateRequest}
                onChanged={reload}
              />
            ) : activeTab === 'process-tracking' ? (
              <ProcessTrackingTab state={processTracking.state} onRetry={processTracking.retry} />
            ) : activeTab === 'sla' ? (
              <SlaTab state={slaTab.state} onRetry={slaTab.retry} />
            ) : activeTab === 'cost-coverage' ? (
              <CostTab state={costTab.state} onRetry={costTab.retry} />
            ) : activeTab === 'audit-trail' ? (
              <AuditTrailTab
                id={id}
                services={auditServices}
                permissions={{
                  canViewAccessLog: hasPermission(user.permissions, Permission.MedicalRequestsViewAccessLog),
                  canVerify: hasPermission(user.permissions, Permission.AuditVerifyIntegrity),
                }}
                refreshKey={auditRefresh}
              />
            ) : activeTab === 'notes' ? (
              <NotesCommunicationTab
                requestId={id}
                services={communicationServices}
                permissions={{
                  canPost: hasPermission(user.permissions, Permission.MedicalRequestsPostMessage),
                  canRecord: hasPermission(user.permissions, Permission.MedicalRequestsRecordExternalMessage),
                  canManageNotes: hasPermission(user.permissions, Permission.MedicalRequestsManageNoteItems),
                  canSendExternal: hasPermission(user.permissions, Permission.MedicalRequestsSendExternalUpdate),
                  canViewClinical: hasPermission(user.permissions, Permission.MedicalRequestsViewClinicalDocuments),
                }}
                closed={detail.closed === true}
                crewName={detail.crew.displayName}
                me={{ userId: user.userId, name: user.displayName }}
              />
            ) : (
              <Panel title={dt(`tabs.${activeTab}`)}>
                <p className="request-detail__coming-soon">{dt('tabs.comingSoon')}</p>
              </Panel>
            )}
          </ErrorBoundary>
        </>
      ) : null}

      <footer className="request-detail__footer print-hidden">
        <button type="button" className="button" onClick={() => navigate(backTo)}>
          <ArrowLeft size={16} aria-hidden="true" />
          {dt('footer.back')}
        </button>
        {detail ? (
          <div className="request-detail__footer-actions">
            {/* The PDF button, set per tab (C4): saved through the browser's print dialog for now. */}
            {pdfButton ? (
              <>
                <button
                  type="button"
                  className="button"
                  onClick={pdfButton.run}
                  title={dt(pdfButton.hint)}
                  aria-describedby="request-detail-pdf-hint"
                >
                  <Download size={16} aria-hidden="true" />
                  {dt(pdfButton.label)}
                </button>
                <span id="request-detail-pdf-hint" className="visually-hidden">
                  {dt(pdfButton.hint)}
                </span>
              </>
            ) : null}
            <button type="button" className="button button--primary" onClick={() => window.print()}>
              <Printer size={16} aria-hidden="true" />
              {dt('footer.print')}
            </button>
          </div>
        ) : null}
      </footer>

      {deciding && detail ? (
        <DecisionDialog
          decision={deciding}
          requestId={id}
          requestNumber={detail.requestNumber}
          version={detail.version}
          service={service}
          onClose={() => setDeciding(null)}
          onDecided={onDecided}
          onChanged={reload}
          onOpenDocuments={() => {
            setDeciding(null)
            navigate(appPaths.requestTab(id, 'documents', from))
          }}
        />
      ) : null}

      {scheduling === 'confirm-schedule' && detail ? (
        <ConfirmScheduleDialog
          requestId={id}
          requestNumber={detail.requestNumber}
          version={detail.version}
          confirmations={confirmations}
          service={service}
          onClose={() => setScheduling(null)}
          onConfirmed={() => finish({ kind: 'confirmed' })}
          onChanged={reload}
        />
      ) : null}

      {scheduling === 'reschedule' && detail ? (
        <RescheduleDialog
          requestId={id}
          requestNumber={detail.requestNumber}
          version={detail.version}
          service={service}
          onClose={() => setScheduling(null)}
          onRescheduled={() => finish({ kind: 'rescheduled' })}
          onChanged={reload}
        />
      ) : null}

      {scheduling === 'upload-document' && detail ? (
        <UploadDocumentDialog
          requestId={id}
          requestNumber={detail.requestNumber}
          // At the Medical Examination stage it is mostly the clinic's report that is uploaded (M5).
          preferredTypeCode={uploadFor ?? (detail.status === 'InProgress' ? 'MEDICAL_EXAM_REPORT' : undefined)}
          service={service}
          onClose={uploadFor ? backToFinalize : () => setScheduling(null)}
          onUploaded={(document) => (uploadFor ? backToFinalize() : finish({ kind: 'uploaded', document }))}
          onChanged={reload}
        />
      ) : null}

      {examining === 'check-in' && detail && schedule ? (
        <CheckInDialog
          requestId={id}
          requestNumber={detail.requestNumber}
          version={detail.version}
          schedule={schedule}
          service={service}
          onClose={() => setExamining(null)}
          onCheckedIn={() => finish({ kind: 'checkedIn' })}
          onChanged={reload}
        />
      ) : null}

      {examining === 'update-progress' && detail && progress ? (
        <UpdateProgressDialog
          requestId={id}
          requestNumber={detail.requestNumber}
          version={detail.version}
          procedures={progress.procedures}
          checkedInAt={schedule?.checkedInAt ?? null}
          timeZoneId={schedule?.timeZoneId ?? null}
          service={service}
          onClose={() => setExamining(null)}
          onUpdated={() => finish({ kind: 'progressUpdated' })}
          onChanged={reload}
        />
      ) : null}

      {recording && detail && schedule ? (
        <RecordResultsDialog
          requestId={id}
          requestNumber={detail.requestNumber}
          version={detail.version}
          documents={readableDocuments}
          restrictedDocuments={stageDocuments.length - readableDocuments.length}
          canUpload={detail.allowedActions.includes('upload-document')}
          checkedInAt={schedule.checkedInAt ?? null}
          timeZoneId={schedule.timeZoneId}
          service={service}
          onClose={() => setRecording(false)}
          onRecorded={() => finish({ kind: 'resultsRecorded' })}
          onChanged={reload}
        />
      ) : null}

      {finalizing && detail ? (
        <FinalizeDialog
          requestId={id}
          requestNumber={detail.requestNumber}
          version={detail.version}
          crewName={detail.crew.displayName}
          outcome={detail.outcome}
          validUntil={validUntil}
          service={service}
          onUpload={detail.allowedActions.includes('upload-document') ? uploadMissing : undefined}
          onClose={() => setFinalizing(false)}
          onFinalized={(_, team) => finish({ kind: 'finalized', team })}
          onChanged={reload}
        />
      ) : null}

      {cancelling && detail ? (
        <CancelDialog
          requestId={id}
          requestNumber={detail.requestNumber}
          status={detail.status}
          version={detail.version}
          service={service}
          onClose={() => setCancelling(false)}
          onCancelled={() => finish({ kind: 'cancelled' })}
          onChanged={reload}
        />
      ) : null}

      {editing && detail ? (
        <EditDialog
          requestId={id}
          requestNumber={detail.requestNumber}
          service={service}
          onClose={() => setEditing(false)}
          onEdited={(fields) => finish({ kind: 'edited', fields })}
          onChanged={reload}
          onCreateRequest={onCreateRequest}
        />
      ) : null}

      {comingSoon ? (
        <Dialog
          title={dt('actions.comingSoonTitle', { action: dt(`actions.${comingSoon}`) })}
          onClose={() => setComingSoon(null)}
          actions={
            <button type="button" className="button button--primary" onClick={() => setComingSoon(null)}>
              {dt('actions.close')}
            </button>
          }
        >
          <p>{dt('actions.comingSoon')}</p>
        </Dialog>
      ) : null}
    </div>
  )
}

type SchedulingDialog = Extract<RequestAction, 'confirm-schedule' | 'reschedule' | 'upload-document'>

/** What the last dialog did, for the success banner. */
type Done =
  | { kind: 'approved' | 'rejected' | 'confirmed' | 'rescheduled' | 'checkedIn' | 'progressUpdated' | 'resultsRecorded' | 'cancelled' }
  | { kind: 'uploaded'; document: StageDocumentUploaded }
  | { kind: 'finalized'; team: string }
  | { kind: 'edited'; fields: EditedField[] }

function doneText(done: Done, part: 'title' | 'message'): string {
  switch (done.kind) {
    case 'approved':
    case 'rejected':
      return dt(`decision.done.${done.kind}.${part}`)
    case 'cancelled':
      return dt(`cancelRequest.done.${part}`)
    case 'edited':
      return done.fields.length === 0
        ? dt(part === 'title' ? 'editRequest.done.unchangedTitle' : 'editRequest.done.unchangedMessage')
        : dt(`editRequest.done.${part}`, { fields: done.fields.map((field) => dt(`editRequest.fields.${field}`)).join(', ') })
    case 'uploaded':
      return dt(`scheduling.done.uploaded.${part}`, { name: done.document.fileName })
    case 'finalized':
      return dt(`scheduling.done.finalized.${part}`, { team: done.team })
    default:
      return dt(`scheduling.done.${done.kind}.${part}`)
  }
}

/**
 * When the page was printed, for the printed copy's note: updated just before the browser lays out the page for
 * printing (flushSync, so the new time is rendered before the print snapshot).
 */
function usePrintTime(): string {
  const [printedAt, setPrintedAt] = useState(() => new Date().toISOString())
  useEffect(() => {
    const update = () => flushSync(() => setPrintedAt(new Date().toISOString()))
    window.addEventListener('beforeprint', update)
    return () => window.removeEventListener('beforeprint', update)
  }, [])
  return printedAt
}

function HeaderMeta({ detail }: { detail: RequestDetail }) {
  return (
    <>
      <CopyableValue
        value={detail.requestNumber}
        copyLabel={dt('copy', { number: detail.requestNumber })}
        copiedLabel={dt('copied')}
        failedLabel={dt('copyFailed')}
      />
      <StatusBadge label={statusLabel(detail.status)} tone={headerStatusTone(detail)} prefix={dt('statusPrefix')} />
      {/* Only sent to viewers who may see the outcome (R3). */}
      {detail.outcome ? (
        <StatusBadge
          label={clearanceLabel(detail.outcome.clearance)}
          tone={clearanceTone(detail.outcome.clearance)}
          prefix={dt('clearancePrefix')}
        />
      ) : null}
    </>
  )
}

/**
 * The status badge's colour. A finalized request keeps the label "Fit-to-Work / Final" for every viewer; its colour
 * follows the outcome only for viewers who may see it (F1), others get the status's own green.
 */
/** Completed through Finalize & Release (F10): older Completed requests keep today's frame. */
function isFinalized(detail: RequestDetail): boolean {
  return detail.finalized === true
}

function headerStatusTone(detail: RequestDetail) {
  const final = detail.status === 'Completed' && detail.outcome ? finalStatusOf(detail.outcome.clearance) : null
  return final ? finalStatusTone(final) : statusTone(detail.status)
}

const ACTION_ICONS: Record<RequestAction, typeof Pencil> = {
  edit: Pencil,
  approve: Check,
  reject: X,
  'confirm-schedule': CalendarCheck,
  'check-in': UserCheck,
  reschedule: CalendarClock,
  'update-progress': ListChecks,
  'record-results': FileCheck,
  finalize: Send,
  'upload-document': Upload,
  escalate: TriangleAlert,
  cancel: XCircle,
}

/**
 * The viewer's allowed actions, in a fixed order (section 9.2, A4). Approve, Reject, Confirm Schedule, Check In,
 * Reschedule, Update Progress and Upload Document open their dialogs.
 * Record Results & Clearance and Finalize & Release open their dialogs too.
 * Cancel and Edit open theirs (medical-request-actions.md).
 */
function HeaderActions({ actions, onSelect }: { actions: RequestAction[]; onSelect: (action: RequestAction) => void }) {
  const ordered = REQUEST_ACTION_ORDER.filter((action) => actions.includes(action))
  return (
    <div className="request-detail__actions" role="group" aria-label={dt('actions.label')}>
      {ordered.map((action) => {
        const Icon = ACTION_ICONS[action]
        return (
          <button
            key={action}
            type="button"
            className={`button${action === 'approve' || action === 'confirm-schedule' ? ' button--primary' : action === 'cancel' || action === 'reject' ? ' request-detail__action--danger' : ''}`}
            onClick={() => onSelect(action)}
          >
            <Icon size={16} aria-hidden="true" />
            {dt(`actions.${action}`)}
          </button>
        )
      })}
    </div>
  )
}

function RequestSummary({ detail }: { detail: RequestDetail }) {
  const { crew, sla } = detail
  const finalSla = slaFinalText(sla)
  const items: SummaryItem[] = [
    {
      id: 'service-purpose',
      label: dt('summary.servicePurpose'),
      value: detail.servicePurpose.purpose,
      secondary: detail.servicePurpose.services.length > 0 ? detail.servicePurpose.services.join(', ') : undefined,
      icon: <Stethoscope size={18} />,
    },
    {
      id: 'deployment',
      label: dt('summary.deployment'),
      value: detail.deployment ? detail.deployment.vesselName : dt('summary.noDeployment'),
      secondary: detail.deployment ? dt('summary.joining', { date: formatDate(detail.deployment.joiningDate) }) : undefined,
      icon: <Ship size={18} />,
    },
    {
      id: 'requested-on',
      label: dt('summary.requestedOn'),
      value: detail.requestedAt ? <time dateTime={detail.requestedAt}>{formatMoment(detail.requestedAt)}</time> : dt('summary.notApplicable'),
      icon: <CalendarDays size={18} />,
    },
    {
      id: 'target-completion',
      label: dt('summary.targetCompletion'),
      value: formatDate(detail.targetCompletion.date),
      secondary: dt('summary.workingDays', { count: detail.targetCompletion.workingDays }),
      icon: <ClipboardCheck size={18} />,
    },
    {
      id: 'sla-status',
      label: dt('summary.slaStatus'),
      value: <StatusBadge label={slaLabel(sla.status)} tone={slaTone(sla.status)} />,
      icon: <Gauge size={18} />,
    },
    // A finalized request: Remaining reads Completed, with the final turnaround under it (F10). Otherwise, once the
    // recorded results stopped the clock (R6), the final result instead of the countdown.
    isFinalized(detail)
      ? {
          id: 'remaining',
          label: dt('summary.remaining'),
          value: dt('summary.completed'),
          secondary: finalSla ?? undefined,
          icon: <Hourglass size={18} />,
        }
      : finalSla
      ? {
          id: 'remaining',
          label: dt('summary.turnaround'),
          value: finalSla,
          secondary: sla.stoppedAt ? dt('summary.stoppedOn', { date: formatMoment(sla.stoppedAt) }) : undefined,
          icon: <Hourglass size={18} />,
        }
      : {
          id: 'remaining',
          label: dt('summary.remaining'),
          value: remainingText(sla),
          secondary: sla.dueDate ? dt('summary.dueOn', { date: formatDate(sla.dueDate) }) : undefined,
          icon: <Hourglass size={18} />,
        },
  ]

  // Results & Clearance once recorded: "Completed – Cleared" with its time, for viewers who may see the outcome (R9).
  const steps: WorkflowStep[] = detail.milestones.map((milestone) => ({
    id: milestone.key,
    label: milestoneLabel(milestone.key),
    state: milestone.state,
    detail: milestone.actualAt ? (
      <>
        {milestone.key === 'fit-to-work' && isFinalized(detail) ? (
          <span className="request-detail__tracker-outcome">{dt('tracker.finalized')}</span>
        ) : null}
        {milestone.key === 'results-clearance' && detail.outcome ? (
          <span className="request-detail__tracker-outcome">
            {dt('tracker.outcome', { clearance: clearanceLabel(detail.outcome.clearance) })}
          </span>
        ) : null}
        <time dateTime={milestone.actualAt}>{formatMoment(milestone.actualAt)}</time>
      </>
    ) : milestone.expectedOn ? (
      dt('tracker.expected', { date: formatDate(milestone.expectedOn) })
    ) : undefined,
  }))

  return (
    <EntitySummaryStrip
      label={dt('summary.label')}
      lead={
        <div className="request-detail__crew">
          {/* TODO(photo): initials until a crew photo store exists (decision 4). */}
          <InitialsAvatar initials={crew.initials} />
          <div className="request-detail__crew-text">
            <p className="request-detail__crew-name">{crew.displayName}</p>
            <p className="request-detail__crew-line">{dt('summary.crewId', { number: crew.employeeNumber })}</p>
            <p className="request-detail__crew-line">{crew.position}</p>
            <p className="request-detail__crew-line request-detail__crew-vessel">
              {crew.vesselName ? <span>{crew.vesselName}</span> : null}
              <StatusBadge label={dt(`summary.employment.${crew.employment}`)} tone={crew.employment === 'Active' ? 'success' : 'neutral'} />
            </p>
          </div>
        </div>
      }
      items={items}
      footer={
        <HorizontalWorkflowTracker
          label={dt('tracker.label')}
          steps={steps}
          stateText={{
            completed: dt('tracker.state.completed'),
            current: dt('tracker.state.current'),
            upcoming: dt('tracker.state.upcoming'),
            stopped: dt('tracker.state.stopped'),
          }}
        />
      }
    />
  )
}
