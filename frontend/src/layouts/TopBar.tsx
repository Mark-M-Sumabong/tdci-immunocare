import type { RefObject } from 'react'
import { Menu, ShieldPlus, X } from 'lucide-react'
import { Permission, hasPermission } from '../auth/permissions.ts'
import { useSession } from '../auth/sessionContext.ts'
import { NotificationBell } from '../features/notifications/NotificationBell.tsx'
import type { ApiHealth } from '../hooks/useApiHealth.ts'
import { UserMenu } from './UserMenu.tsx'

type TopBarProps = {
  menuButtonRef: RefObject<HTMLButtonElement | null>
  sidebarOpen: boolean
  onToggleSidebar: () => void
  health: ApiHealth
  onRecheckHealth: () => void
}

const healthLabel: Record<ApiHealth['kind'], string> = {
  checking: 'Checking API…',
  healthy: 'API online',
  unavailable: 'API offline',
}

export function TopBar({ menuButtonRef, sidebarOpen, onToggleSidebar, health, onRecheckHealth }: TopBarProps) {
  const { user } = useSession()
  return (
    <header className="topbar">
      <button
        ref={menuButtonRef}
        type="button"
        className="topbar__menu"
        aria-label={sidebarOpen ? 'Close navigation' : 'Open navigation'}
        aria-expanded={sidebarOpen}
        onClick={onToggleSidebar}
      >
        {sidebarOpen ? <X size={20} /> : <Menu size={20} />}
      </button>

      <div className="brand">
        <div className="brand__synapse">
          <svg viewBox="0 0 32 32" width="28" height="28" aria-hidden="true">
            <circle cx="16" cy="16" r="14" fill="none" stroke="currentColor" strokeWidth="2.5" />
            <circle cx="16" cy="16" r="4" fill="currentColor" />
            <path d="M16 2v8M16 22v8M2 16h8M22 16h8" stroke="currentColor" strokeWidth="2.5" />
          </svg>
          <span className="brand__synapse-name">SYNAPSE</span>
        </div>
        <span className="brand__divider" aria-hidden="true" />
        <div className="brand__product">
          <ShieldPlus className="brand__product-icon" size={30} aria-hidden="true" />
          <div>
            <div className="brand__product-name">
              ImmunoCare<sup>®</sup>
            </div>
            <div className="brand__product-tagline">Medical Management &amp; Workforce Readiness Intelligence</div>
          </div>
        </div>
      </div>

      <div className="topbar__actions">
        <button
          type="button"
          className={`api-status api-status--${health.kind}`}
          onClick={onRecheckHealth}
          title={health.kind === 'unavailable' ? `${health.message} Click to check again.` : 'Click to check again.'}
        >
          <span className="api-status__dot" aria-hidden="true" />
          <span className="api-status__label">{healthLabel[health.kind]}</span>
        </button>

        {/* Every notice is about a medical request, a crew record or a clearance. */}
        {[Permission.MedicalRequestsView, Permission.CrewRecordsView, Permission.CrewRecordsVerifyClearance].some((permission) => hasPermission(user.permissions, permission)) ? <NotificationBell /> : null}

        <UserMenu />
      </div>
    </header>
  )
}
