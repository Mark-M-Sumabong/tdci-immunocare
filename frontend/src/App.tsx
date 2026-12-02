import { useState } from 'react'
import { AppShell } from './layouts/AppShell.tsx'
import { findNavLabel } from './layouts/navigation.ts'
import { ComingSoonPage } from './pages/ComingSoonPage.tsx'
import { DashboardPage } from './pages/DashboardPage.tsx'

export default function App() {
  const [activeKey, setActiveKey] = useState('dashboard')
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

  return (
    <AppShell activeKey={activeKey} onNavigate={navigate} onQuickAccess={openQuickAccess}>
      {activeKey === 'dashboard' ? (
        <DashboardPage onNavigate={navigate} quickAccessRequest={quickAccessRequest} />
      ) : (
        <ComingSoonPage title={findNavLabel(activeKey)} />
      )}
    </AppShell>
  )
}
