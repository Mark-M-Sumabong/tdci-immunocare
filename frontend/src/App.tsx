import { lazy, Suspense, useCallback, useEffect, useRef, useState } from 'react'
import { Permission, hasPermission } from './auth/permissions.ts'
import { useSession } from './auth/sessionContext.ts'
import { ErrorBoundary } from './components/feedback/ErrorBoundary.tsx'
import { PageLoading } from './components/feedback/PageLoading.tsx'
import { recordRights } from './features/crew-medical-records/hub/recordRights.ts'
import { readDraftIdFromUrl } from './features/medical-requests/create/draftUrl.ts'
import { readWizardStart, wizardStartQuery, type WizardStart } from './features/medical-requests/create/renewalUrl.ts'
import { pemeTabs } from './features/peme-certificates/certificateRights.ts'
import { t } from './i18n/i18n.ts'
import { AppShell } from './layouts/AppShell.tsx'
import { canOpen, findNavLabel, PEME_REQUESTS, startPage } from './layouts/navigation.ts'
import { ComingSoonPage } from './pages/ComingSoonPage.tsx'
import { DashboardPage } from './pages/DashboardPage.tsx'
import { NoAccessPage } from './pages/NoAccessPage.tsx'
import { appPaths, navigate as navigateTo, useAppRoute } from './routes/appRoute.ts'
import { requestLeave } from './routes/leaveGuard.ts'

// Loaded the first time they are opened (platform-hardening.md, 2.5), so the first screen downloads only what it needs.
// The dashboard and the small pages stay in the main bundle. The submitted page is loaded too: it shares the wizard's
// panels, which would otherwise pull the create wizard into the main bundle (IM-234).
const CreateMedicalRequestPage = lazy(() =>
  import('./features/medical-requests/create/CreateMedicalRequestPage.tsx').then((module) => ({ default: module.CreateMedicalRequestPage })),
)
const RequestDetailPage = lazy(() =>
  import('./features/medical-requests/detail/RequestDetailPage.tsx').then((module) => ({ default: module.RequestDetailPage })),
)
const RequestActionPage = lazy(() =>
  import('./features/medical-requests/detail/actions/RequestActionPage.tsx').then((module) => ({ default: module.RequestActionPage })),
)
const SubmittedPage = lazy(() =>
  import('./features/medical-requests/submitted/SubmittedPage.tsx').then((module) => ({ default: module.SubmittedPage })),
)
const MyRequestsPage = lazy(() => import('./features/medical-requests/list/MyRequestsPage.tsx').then((module) => ({ default: module.MyRequestsPage })))
const ApprovalsPage = lazy(() => import('./features/medical-requests/list/ApprovalsPage.tsx').then((module) => ({ default: module.ApprovalsPage })))
const ClarificationsPage = lazy(() =>
  import('./features/medical-requests/approvals/clarifications/ClarificationsPage.tsx').then((module) => ({ default: module.ClarificationsPage })),
)
const ApprovalsQueuePage = lazy(() =>
  import('./features/medical-requests/approvals/queue/ApprovalsQueuePage.tsx').then((module) => ({ default: module.ApprovalsQueuePage })),
)
const ApprovalChangesPage = lazy(() =>
  import('./features/medical-requests/list/ApprovalChangesPage.tsx').then((module) => ({ default: module.ApprovalChangesPage })),
)
const TeamRequestsHubPage = lazy(() =>
  import('./features/medical-requests/tracking/hub/TeamRequestsHubPage.tsx').then((module) => ({ default: module.TeamRequestsHubPage })),
)
const TrackFlowPage = lazy(() =>
  import('./features/medical-requests/tracking/flow/TrackFlowPage.tsx').then((module) => ({ default: module.TrackFlowPage })),
)
const CrewMedicalRecordsPage = lazy(() =>
  import('./features/crew-medical-records/hub/CrewMedicalRecordsPage.tsx').then((module) => ({ default: module.CrewMedicalRecordsPage })),
)
const CreateMedicalRecordWizard = lazy(() =>
  import('./features/crew-medical-records/create/CreateMedicalRecordWizard.tsx').then((module) => ({ default: module.CreateMedicalRecordWizard })),
)
const RecordUpdateWizard = lazy(() =>
  import('./features/crew-medical-records/actions/recordUpdate/RecordUpdateWizard.tsx').then((module) => ({ default: module.RecordUpdateWizard })),
)
const RecordApprovalsPage = lazy(() =>
  import('./features/crew-medical-records/actions/recordUpdate/RecordApprovalsPage.tsx').then((module) => ({ default: module.RecordApprovalsPage })),
)
const SummarySetupPage = lazy(() =>
  import('./features/crew-medical-records/actions/medicalSummary/SummarySetupPage.tsx').then((module) => ({ default: module.SummarySetupPage })),
)
const SummaryResultPage = lazy(() =>
  import('./features/crew-medical-records/actions/medicalSummary/SummaryResultPage.tsx').then((module) => ({ default: module.SummaryResultPage })),
)
const DeploymentClearanceWizard = lazy(() =>
  import('./features/crew-medical-records/actions/deploymentClearance/DeploymentClearanceWizard.tsx').then((module) => ({ default: module.DeploymentClearanceWizard })),
)
const ClearanceVerificationPage = lazy(() =>
  import('./features/crew-medical-records/actions/deploymentClearance/verify/ClearanceVerificationPage.tsx').then((module) => ({ default: module.ClearanceVerificationPage })),
)
const ComplianceReportPage = lazy(() =>
  import('./features/crew-medical-records/compliance/ComplianceReportPage.tsx').then((module) => ({ default: module.ComplianceReportPage })),
)
const RecordRequestsPage = lazy(() =>
  import('./features/crew-medical-records/requests/RecordRequestsPage.tsx').then((module) => ({ default: module.RecordRequestsPage })),
)
const WorkforceReadinessPage = lazy(() =>
  import('./features/workforce-readiness/WorkforceReadinessPage.tsx').then((module) => ({ default: module.WorkforceReadinessPage })),
)
const CertificatesPage = lazy(() =>
  import('./features/peme-certificates/CertificatesPage.tsx').then((module) => ({ default: module.CertificatesPage })),
)
const PemeRequestsPage = lazy(() =>
  import('./features/peme-certificates/PemeRequestsPage.tsx').then((module) => ({ default: module.PemeRequestsPage })),
)
const PemeRulesPage = lazy(() => import('./features/peme-certificates/PemeRulesPage.tsx').then((module) => ({ default: module.PemeRulesPage })))
const CrewRecordPage = lazy(() =>
  import('./features/crew-medical-records/record/CrewRecordPage.tsx').then((module) => ({ default: module.CrewRecordPage })),
)
const ClinicsPage = lazy(() => import('./features/clinic-management/ClinicsPage.tsx').then((module) => ({ default: module.ClinicsPage })))
const ClinicPage = lazy(() => import('./features/clinic-management/detail/ClinicPage.tsx').then((module) => ({ default: module.ClinicPage })))
const ReportsPage = lazy(() => import('./features/reports/ReportsPage.tsx').then((module) => ({ default: module.ReportsPage })))
const UsersPage = lazy(() => import('./pages/UsersPage.tsx').then((module) => ({ default: module.UsersPage })))
const AuditPage = lazy(() => import('./pages/AuditPage.tsx').then((module) => ({ default: module.AuditPage })))

const CREATE_REQUEST = 'medical-requests/create'
const MY_REQUESTS = 'medical-requests/mine'
const APPROVALS = 'medical-requests/approvals'
const CREW_VERIFY = 'crew-records/verify'
const TEAM_REQUESTS = 'medical-requests/team'
const CREW_RECORDS = 'crew-records/all'
const CREW_REQUESTS = 'crew-records/requests'
const WORKFORCE = 'workforce'
const PEME = 'peme'
const CLINICS = 'clinics'
const REPORTS = 'reports'
const CREW_CERTIFICATES = 'crew-records/certificates'

export default function App() {
  const { user } = useSession()
  // A draft link (?draft=<id>) or a start for a crew member (?renew= or ?for=) opens Create Request; otherwise the dashboard if the user's roles allow it, else the first page they may open.
  const [activeKey, setActiveKey] = useState(() =>
    (readDraftIdFromUrl() !== null || readWizardStart() !== null) && canOpen(user.permissions, CREATE_REQUEST) ? CREATE_REQUEST : (startPage(user.permissions) ?? 'dashboard'),
  )
  const canApprove = hasPermission(user.permissions, Permission.MedicalRequestsApprove)
  const canViewQueue = hasPermission(user.permissions, Permission.MedicalRequestsViewApprovalsQueue)
  // Goes up by one each time the sidebar's Quick Access button is used; 0 means "no request".
  const [quickAccessRequest, setQuickAccessRequest] = useState(0)
  // A few pages have their own address (section 14.15); everything else is chosen by menu key at "/".
  const route = useAppRoute()

  // Leaving an address page with Back (not through the menu) lands on the start page, never on an old wizard.
  const previousRoute = useRef(route.kind)
  const menuChosen = useRef(false)
  useEffect(() => {
    if (previousRoute.current !== 'menu' && route.kind === 'menu' && !menuChosen.current) {
      setActiveKey(startPage(user.permissions) ?? 'dashboard')
    }
    previousRoute.current = route.kind
    menuChosen.current = false
  }, [route.kind, user.permissions])

  // An action page with unsaved changes asks first, before the menu's choice takes effect.
  const navigate = (key: string) => requestLeave(() => openMenu(key))

  const openMenu = (key: string) => {
    setQuickAccessRequest(0)
    setActiveKey(key)
    // My Requests has its own address (medical-request-list.md), so Back from a request returns to it.
    if (key === MY_REQUESTS) {
      navigateTo(appPaths.myRequests)
      return
    }
    // So does Approvals (medical-request-approvals.md, A6). Without the approve permission only its Changes view is theirs.
    if (key === APPROVALS) {
      navigateTo(canViewQueue || canApprove ? appPaths.approvals : appPaths.approvalChanges)
      return
    }
    // And Team Requests (medical-request-tracking.md).
    if (key === TEAM_REQUESTS) {
      navigateTo(appPaths.teamRequests)
      return
    }
    // And the crew medical records (crew-medical-records.md).
    if (key === CREW_RECORDS) {
      navigateTo(appPaths.crewRecords)
      return
    }
    // And Record Requests (record-requests.md, R-1).
    if (key === CREW_REQUESTS) {
      navigateTo(appPaths.crewRequests)
      return
    }
    if (key === CREW_VERIFY) {
      navigateTo(appPaths.crewVerify())
      return
    }
    // And Workforce Readiness (workforce-readiness.md, W-1).
    if (key === WORKFORCE) {
      navigateTo(appPaths.workforce)
      return
    }
    // And PEME & Certificates (peme-certificates.md, P-1). Certificates & Clearances is the same list, for those who may see it (P-2).
    if (key === PEME || (key === CREW_CERTIFICATES && canOpen(user.permissions, PEME))) {
      navigateTo(appPaths.peme)
      return
    }
    // And Clinic Management (clinic-management.md, L-1).
    if (key === CLINICS) {
      navigateTo(appPaths.clinics)
      return
    }
    // And Reports & Analytics (reports-analytics.md, R-1).
    if (key === REPORTS) {
      navigateTo(appPaths.reports)
      return
    }
    if (key === PEME_REQUESTS) {
      navigateTo(appPaths.pemeRequests)
      return
    }
    if (route.kind !== 'menu') {
      menuChosen.current = true
      navigateTo(appPaths.home)
    }
  }

  const openQuickAccess = () =>
    requestLeave(() => {
      openMenu('dashboard')
      setQuickAccessRequest((count) => count + 1)
    })

  // GET /api/medical-requests/{id} answered with the caller's own draft: continue it in the wizard. Replacing the
  // address keeps Back from returning to the detail address, which would open the wizard again.
  const openDraft = useCallback((draftId: number) => {
    menuChosen.current = true
    setQuickAccessRequest(0)
    setActiveKey(CREATE_REQUEST)
    navigateTo(`${appPaths.home}?draft=${draftId}`, { replace: true })
  }, [])

  // The wizard, started for a crew member: Request Renewal in the crew medical records (crew-medical-records.md, C-3), or
  // from Workforce Readiness (workforce-readiness.md, W-4) or PEME & Certificates (peme-certificates.md, P-3).
  const startRequest = useCallback((start: WizardStart) => {
    menuChosen.current = true
    setQuickAccessRequest(0)
    setActiveKey(CREATE_REQUEST)
    navigateTo(`${appPaths.home}${wizardStartQuery(start)}`)
  }, [])

  const canViewRequests = hasPermission(user.permissions, Permission.MedicalRequestsView)

  const page = () => {
    if (route.kind === 'submitted' || route.kind === 'request' || route.kind === 'request-action') {
      if (!canViewRequests) {
        return <NoAccessPage title={findNavLabel('medical-requests')} hasAnyPage={startPage(user.permissions) !== null} />
      }
      if (route.kind === 'request-action') {
        return <RequestActionPage key={`${route.id}:${route.action}`} id={route.id} action={route.action} from={route.from} onOpenDraft={openDraft} />
      }
      return route.kind === 'submitted' ? (
        // A new key starts a fresh wizard: nothing of the submitted draft carries over.
        <SubmittedPage key={route.id} id={route.id} onCreateAnother={() => navigate(CREATE_REQUEST)} />
      ) : (
        // Keyed by id only: switching tabs keeps the page (and its once-per-load frame) and only changes the address.
        <RequestDetailPage
          key={route.id}
          id={route.id}
          tab={route.tab}
          from={route.from}
          onOpenDraft={openDraft}
          // TODO(follow-up-prefill): opens an empty request; the wizard can't start as a Follow-up yet (R12).
          onCreateRequest={canOpen(user.permissions, CREATE_REQUEST) ? () => navigate(CREATE_REQUEST) : undefined}
          onCreateClearance={canOpen(user.permissions, CREW_RECORDS) && recordRights(user.permissions).createClearance ? (crewId) => navigateTo(appPaths.crewClearanceNew(crewId)) : undefined}
        />
      )
    }
    if (route.kind === 'my-requests') {
      // The detail page's breadcrumb and Back to List lead here.
      return canOpen(user.permissions, MY_REQUESTS) ? (
        <MyRequestsPage onCreateRequest={canOpen(user.permissions, CREATE_REQUEST) ? () => navigate(CREATE_REQUEST) : undefined} />
      ) : (
        <NoAccessPage title={findNavLabel(MY_REQUESTS)} hasAnyPage={startPage(user.permissions) !== null} />
      )
    }
    if (route.kind === 'clarifications') {
      // The people who are asked don't approve, so this needs no queue permission: only what the conversation needs.
      return canOpen(user.permissions, APPROVALS) && hasPermission(user.permissions, Permission.MedicalRequestsViewCommunication) ? (
        <ClarificationsPage />
      ) : (
        <NoAccessPage title={findNavLabel(APPROVALS)} hasAnyPage={startPage(user.permissions) !== null} />
      )
    }
    if (route.kind === 'approvals' || route.kind === 'approval-changes') {
      // The detail page's breadcrumb and Back to List lead here when a request was opened from the queue (A6).
      return canOpen(user.permissions, APPROVALS) ? (
        // Holders of the queue get it (medical-request-actions.md, X-15); everyone else keeps the earlier page.
        route.kind === 'approvals' && canViewQueue ? (
          <ApprovalsQueuePage />
        ) : route.kind === 'approvals' && canApprove ? (
          <ApprovalsPage />
        ) : (
          <ApprovalChangesPage />
        )
      ) : (
        <NoAccessPage title={findNavLabel(APPROVALS)} hasAnyPage={startPage(user.permissions) !== null} />
      )
    }
    if (route.kind === 'team-requests' || route.kind === 'track' || route.kind === 'track-request') {
      if (!canOpen(user.permissions, TEAM_REQUESTS)) {
        return <NoAccessPage title={findNavLabel(TEAM_REQUESTS)} hasAnyPage={startPage(user.permissions) !== null} />
      }
      return route.kind === 'team-requests' ? <TeamRequestsHubPage /> : <TrackFlowPage route={route} />
    }
    if (route.kind === 'crew-records' || route.kind === 'crew-record' || route.kind === 'crew-record-new') {
      if (!canOpen(user.permissions, CREW_RECORDS)) {
        return <NoAccessPage title={findNavLabel('crew-records')} hasAnyPage={startPage(user.permissions) !== null} />
      }
      const hub = (startUpload: { crewId: number | null } | null) => (
        <CrewMedicalRecordsPage
          // Another key, so the address that asks for the upload always opens it.
          key={startUpload ? 'upload' : 'hub'}
          onOpenHistory={() => navigate('crew-records/history')}
          onRequestRenewal={(crewId) => startRequest({ kind: 'renew', crewId })}
          startUpload={startUpload}
        />
      )
      if (route.kind === 'crew-record-new') {
        const rights = recordRights(user.permissions)
        // Upload Certificate is a dialog on the hub; an older draft with several certificates still opens in the wizard.
        if (route.upload && rights.upload) return hub(route.upload)
        return rights.create || (rights.upload && route.draft) ? (
          <CreateMedicalRecordWizard />
        ) : (
          <NoAccessPage title={t('crewMedicalRecords.create.title.create')} hasAnyPage={startPage(user.permissions) !== null} />
        )
      }
      return route.kind === 'crew-records' ? (
        hub(null)
      ) : (
        <CrewRecordPage key={route.crewId} crewId={route.crewId} onRequestRenewal={(crewId) => startRequest({ kind: 'renew', crewId })} />
      )
    }
    if (route.kind === 'crew-requests') {
      return canOpen(user.permissions, CREW_REQUESTS) ? (
        <RecordRequestsPage />
      ) : (
        <NoAccessPage title={findNavLabel(CREW_REQUESTS)} hasAnyPage={startPage(user.permissions) !== null} />
      )
    }
    if (route.kind === 'crew-compliance') {
      return canOpen(user.permissions, CREW_RECORDS) && recordRights(user.permissions).viewCompliance ? (
        <ComplianceReportPage onRequestRenewal={(crewId) => startRequest({ kind: 'renew', crewId })} />
      ) : (
        <NoAccessPage title={t('crewMedicalRecords.compliance.report.title')} hasAnyPage={startPage(user.permissions) !== null} />
      )
    }
    if (route.kind === 'crew-record-update' || route.kind === 'crew-record-approvals') {
      // Both show clinical values, so status-level access isn't enough. Who may prepare or decide is the server's answer.
      const { clinical } = recordRights(user.permissions)
      const approvals = route.kind === 'crew-record-approvals'
      return clinical && canOpen(user.permissions, approvals ? APPROVALS : CREW_RECORDS) ? (
        approvals ? <RecordApprovalsPage /> : <RecordUpdateWizard />
      ) : (
        <NoAccessPage title={approvals ? findNavLabel(APPROVALS) : t('crewMedicalRecords.actions.update.title')} hasAnyPage={startPage(user.permissions) !== null} />
      )
    }
    if (route.kind === 'crew-summary-new' || route.kind === 'crew-summary') {
      const setup = route.kind === 'crew-summary-new'
      if (!canOpen(user.permissions, CREW_RECORDS) || (setup && !recordRights(user.permissions).summary)) {
        return <NoAccessPage title={t(`crewMedicalRecords.actions.summary.${setup ? 'title' : 'result'}`)} hasAnyPage={startPage(user.permissions) !== null} />
      }
      return setup ? <SummarySetupPage key={route.crewId} crewId={route.crewId} /> : <SummaryResultPage key={route.id} id={route.id} />
    }
    if (route.kind === 'crew-clearance-new' || route.kind === 'crew-clearance') {
      const starting = route.kind === 'crew-clearance-new'
      // The page follows the address itself: a draft's address changes once it is saved.
      return canOpen(user.permissions, CREW_RECORDS) && (!starting || recordRights(user.permissions).createClearance) ? (
        <DeploymentClearanceWizard />
      ) : (
        <NoAccessPage title={t(`crewMedicalRecords.actions.clearance.${starting ? 'title' : 'oneTitle'}`)} hasAnyPage={startPage(user.permissions) !== null} />
      )
    }
    if (route.kind === 'crew-verify') {
      return canOpen(user.permissions, CREW_VERIFY) ? (
        <ClearanceVerificationPage key={route.clearanceId} clearanceId={route.clearanceId} />
      ) : (
        <NoAccessPage title={findNavLabel(CREW_VERIFY)} hasAnyPage={startPage(user.permissions) !== null} />
      )
    }
    if (route.kind === 'workforce') {
      return canOpen(user.permissions, WORKFORCE) ? (
        <WorkforceReadinessPage onRequestMedical={(crewId) => startRequest({ kind: 'for', crewId })} />
      ) : (
        <NoAccessPage title={findNavLabel(WORKFORCE)} hasAnyPage={startPage(user.permissions) !== null} />
      )
    }
    if (route.kind === 'peme') {
      if (!canOpen(user.permissions, PEME) || !pemeTabs(user.permissions).includes(route.tab)) {
        return <NoAccessPage title={findNavLabel(PEME)} hasAnyPage={startPage(user.permissions) !== null} />
      }
      return route.tab === 'requests' ? (
        <PemeRequestsPage />
      ) : route.tab === 'rules' ? (
        <PemeRulesPage />
      ) : (
        <CertificatesPage onRequest={(crewId, certificate) => startRequest({ kind: 'for', crewId, certificate })} />
      )
    }
    if (route.kind === 'clinics' || route.kind === 'clinic') {
      return canOpen(user.permissions, CLINICS) ? (
        route.kind === 'clinic' ? <ClinicPage key={route.id} clinicId={route.id} tab={route.tab} affected={route.affected} /> : <ClinicsPage />
      ) : (
        <NoAccessPage title={findNavLabel(CLINICS)} hasAnyPage={startPage(user.permissions) !== null} />
      )
    }
    if (route.kind === 'reports') {
      return canOpen(user.permissions, REPORTS) ? <ReportsPage /> : <NoAccessPage title={findNavLabel(REPORTS)} hasAnyPage={startPage(user.permissions) !== null} />
    }
    // The menu only offers allowed pages; this also covers shortcuts and a user with no access at all.
    if (!canOpen(user.permissions, activeKey)) {
      return <NoAccessPage title={findNavLabel(activeKey)} hasAnyPage={startPage(user.permissions) !== null} />
    }
    switch (activeKey) {
      case 'dashboard':
        return (
          <DashboardPage
            onNavigate={navigate}
            onViewAttention={canOpen(user.permissions, WORKFORCE) ? () => navigateTo(`${appPaths.workforce}?preset=needs-attention`) : undefined}
            onViewRequests={canOpen(user.permissions, TEAM_REQUESTS) ? () => navigate(TEAM_REQUESTS) : undefined}
            onViewCertificates={canOpen(user.permissions, PEME) ? () => navigate(PEME) : undefined}
            quickAccessRequest={quickAccessRequest}
          />
        )
      case CREATE_REQUEST:
        // Cancel goes back to where the user can see their requests.
        return (
          <CreateMedicalRequestPage
            onCancel={() => navigate(canOpen(user.permissions, MY_REQUESTS) ? MY_REQUESTS : (startPage(user.permissions) ?? 'dashboard'))}
          />
        )
      // The start page of a user who may open nothing else.
      case REPORTS:
        return <ReportsPage />
      case 'settings/users':
        return <UsersPage />
      case 'settings/audit':
        return <AuditPage />
      default:
        return <ComingSoonPage title={findNavLabel(activeKey)} />
    }
  }

  // The menu item of the page shown: a request's is the list it was opened from.
  const menuKey = () => {
    switch (route.kind) {
      case 'submitted':
        return CREATE_REQUEST
      case 'approvals':
      case 'approval-changes':
      case 'clarifications':
      case 'crew-record-approvals':
        return APPROVALS
      case 'team-requests':
      case 'track':
      case 'track-request':
        return TEAM_REQUESTS
      case 'crew-records':
      case 'crew-compliance':
      case 'crew-record':
      case 'crew-record-new':
      case 'crew-record-update':
      case 'crew-summary-new':
      case 'crew-summary':
      case 'crew-clearance-new':
      case 'crew-clearance':
        return CREW_RECORDS
      case 'crew-requests':
        return CREW_REQUESTS
      case 'crew-verify':
        return CREW_VERIFY
      case 'workforce':
        return WORKFORCE
      case 'peme':
        return PEME
      case 'clinics':
      case 'clinic':
        return CLINICS
      case 'reports':
        return REPORTS
      case 'request':
      case 'request-action':
        return route.from === null ? MY_REQUESTS : route.from === 'team' ? TEAM_REQUESTS : APPROVALS
      case 'my-requests':
        return MY_REQUESTS
      default:
        return activeKey
    }
  }

  return (
    <AppShell
      activeKey={menuKey()}
      onNavigate={navigate}
      onQuickAccess={openQuickAccess}
    >
      {/* A page that fails to render leaves the menu usable; moving to another page clears the error. */}
      <ErrorBoundary scope="page" resetKey={`${JSON.stringify(route)}:${activeKey}`}>
        <Suspense fallback={<PageLoading />}>{page()}</Suspense>
      </ErrorBoundary>
    </AppShell>
  )
}
