import { useEffect, useRef, useState, type ReactNode } from 'react'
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

  const menuButton = useRef<HTMLButtonElement>(null)

  // Esc closes the phone menu and puts the keyboard back on the button that opened it.
  useEffect(() => {
    if (!sidebarOpen) {
      return
    }
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !event.defaultPrevented) {
        setSidebarOpen(false)
        menuButton.current?.focus()
      }
    }
    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [sidebarOpen])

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
        menuButtonRef={menuButton}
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
