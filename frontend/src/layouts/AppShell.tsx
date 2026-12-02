import { useState, type ReactNode } from 'react'
import { useApiHealth } from '../hooks/useApiHealth.ts'
import { Sidebar } from './Sidebar.tsx'
import { TopBar } from './TopBar.tsx'
import './AppShell.css'

type AppShellProps = {
  activeKey: string
  onNavigate: (key: string) => void
  /** Sidebar's Quick Access button: show the dashboard's Quick Access bar. */
  onQuickAccess: () => void
  children: ReactNode
}

export function AppShell({ activeKey, onNavigate, onQuickAccess, children }: AppShellProps) {
  const [sidebarOpen, setSidebarOpen] = useState(false)
  const { health, recheck } = useApiHealth()

  const navigate = (key: string) => {
    onNavigate(key)
    setSidebarOpen(false)
  }

  const openQuickAccess = () => {
    onQuickAccess()
    setSidebarOpen(false)
  }

  return (
    <div className="app-shell">
      <TopBar
        sidebarOpen={sidebarOpen}
        onToggleSidebar={() => setSidebarOpen((open) => !open)}
        health={health}
        onRecheckHealth={recheck}
      />
      <Sidebar activeKey={activeKey} open={sidebarOpen} onNavigate={navigate} onQuickAccess={openQuickAccess} />
      {sidebarOpen && <div className="sidebar-backdrop" onClick={() => setSidebarOpen(false)} aria-hidden="true" />}
      <main className="app-main">{children}</main>
    </div>
  )
}
