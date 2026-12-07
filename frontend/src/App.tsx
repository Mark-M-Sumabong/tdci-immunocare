import { useEffect, useRef, useState } from 'react'
import { Permission, hasPermission } from './auth/permissions.ts'
import { useSession } from './auth/sessionContext.ts'
import { CreateMedicalRequestPage } from './features/medical-requests/create/CreateMedicalRequestPage.tsx'
import { readDraftIdFromUrl } from './features/medical-requests/create/draftUrl.ts'
import { RequestDetailPlaceholder } from './features/medical-requests/detail/RequestDetailPlaceholder.tsx'
import { SubmittedPage } from './features/medical-requests/submitted/SubmittedPage.tsx'
import { AppShell } from './layouts/AppShell.tsx'
import { canOpen, findNavLabel, startPage } from './layouts/navigation.ts'
import { ComingSoonPage } from './pages/ComingSoonPage.tsx'
import { DashboardPage } from './pages/DashboardPage.tsx'
import { NoAccessPage } from './pages/NoAccessPage.tsx'
import { AuditPage } from './pages/AuditPage.tsx'
import { UsersPage } from './pages/UsersPage.tsx'
import { appPaths, navigate as navigateTo, useAppRoute } from './routes/appRoute.ts'

const CREATE_REQUEST = 'medical-requests/create'

export default function App() {
  const { user } = useSession()
  // A draft link (?draft=<id>) opens Create Request; otherwise the dashboard if the user's roles allow it, else the first page they may open.
  const [activeKey, setActiveKey] = useState(() =>
    readDraftIdFromUrl() !== null && canOpen(user.permissions, CREATE_REQUEST) ? CREATE_REQUEST : (startPage(user.permissions) ?? 'dashboard'),
  )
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

  const navigate = (key: string) => {
    setQuickAccessRequest(0)
    setActiveKey(key)
    if (route.kind !== 'menu') {
      menuChosen.current = true
      navigateTo(appPaths.home)
    }
  }

  const openQuickAccess = () => {
    navigate('dashboard')
    setQuickAccessRequest((count) => count + 1)
  }

  const canViewRequests = hasPermission(user.permissions, Permission.MedicalRequestsView)

  const page = () => {
    if (route.kind === 'submitted' || route.kind === 'request') {
      if (!canViewRequests) {
        return <NoAccessPage title={findNavLabel('medical-requests')} hasAnyPage={startPage(user.permissions) !== null} />
      }
      return route.kind === 'submitted' ? (
        // A new key starts a fresh wizard: nothing of the submitted draft carries over.
        <SubmittedPage key={route.id} id={route.id} onCreateAnother={() => navigate(CREATE_REQUEST)} />
      ) : (
        <RequestDetailPlaceholder key={route.id} id={route.id} />
      )
    }
    // The menu only offers allowed pages; this also covers shortcuts and a user with no access at all.
    if (!canOpen(user.permissions, activeKey)) {
      return <NoAccessPage title={findNavLabel(activeKey)} hasAnyPage={startPage(user.permissions) !== null} />
    }
    switch (activeKey) {
      case 'dashboard':
        return <DashboardPage onNavigate={navigate} quickAccessRequest={quickAccessRequest} />
      case CREATE_REQUEST:
        // Cancel goes back to where the user can see their requests; until My Requests exists, the start page.
        return <CreateMedicalRequestPage onCancel={() => navigate(startPage(user.permissions) ?? 'dashboard')} />
      case 'settings/users':
        return <UsersPage />
      case 'settings/audit':
        return <AuditPage />
      default:
        return <ComingSoonPage title={findNavLabel(activeKey)} />
    }
  }

  return (
    <AppShell
      activeKey={route.kind === 'submitted' ? CREATE_REQUEST : route.kind === 'request' ? 'medical-requests/mine' : activeKey}
      onNavigate={navigate}
      onQuickAccess={openQuickAccess}
    >
      {page()}
    </AppShell>
  )
}
