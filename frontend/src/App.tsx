import { useState } from 'react'
import { useSession } from './auth/sessionContext.ts'
import { CreateMedicalRequestPage } from './features/medical-requests/create/CreateMedicalRequestPage.tsx'
import { readDraftIdFromUrl } from './features/medical-requests/create/draftUrl.ts'
import { AppShell } from './layouts/AppShell.tsx'
import { canOpen, findNavLabel, startPage } from './layouts/navigation.ts'
import { ComingSoonPage } from './pages/ComingSoonPage.tsx'
import { DashboardPage } from './pages/DashboardPage.tsx'
import { NoAccessPage } from './pages/NoAccessPage.tsx'
import { AuditPage } from './pages/AuditPage.tsx'
import { UsersPage } from './pages/UsersPage.tsx'

const CREATE_REQUEST = 'medical-requests/create'

export default function App() {
  const { user } = useSession()
  // A draft link (?draft=<id>) opens Create Request; otherwise the dashboard if the user's roles allow it, else the first page they may open.
  const [activeKey, setActiveKey] = useState(() =>
    readDraftIdFromUrl() !== null && canOpen(user.permissions, CREATE_REQUEST) ? CREATE_REQUEST : (startPage(user.permissions) ?? 'dashboard'),
  )
  // Goes up by one each time the sidebar's Quick Access button is used; 0 means "no request".
  const [quickAccessRequest, setQuickAccessRequest] = useState(0)

  const navigate = (key: string) => {
    setQuickAccessRequest(0)
    setActiveKey(key)
  }

  const openQuickAccess = () => {
    setActiveKey('dashboard')
    setQuickAccessRequest((count) => count + 1)
  }

  const page = () => {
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
    <AppShell activeKey={activeKey} onNavigate={navigate} onQuickAccess={openQuickAccess}>
      {page()}
    </AppShell>
  )
}
