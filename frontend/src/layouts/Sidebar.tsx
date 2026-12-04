import { ChevronDown, ChevronRight, Zap } from 'lucide-react'
import { useState } from 'react'
import { Permission, hasPermission } from '../auth/permissions.ts'
import { useSession } from '../auth/sessionContext.ts'
import { visibleNavigation } from './navigation.ts'

type SidebarProps = {
  activeKey: string
  open: boolean
  onNavigate: (key: string) => void
  /** Opens the dashboard and scrolls to its Quick Access bar. */
  onQuickAccess: () => void
}

export function Sidebar({ activeKey, open, onNavigate, onQuickAccess }: SidebarProps) {
  const { user } = useSession()
  const [expanded, setExpanded] = useState<Record<string, boolean>>({ 'medical-requests': true })
  // Only the modules this user's roles allow (module access); the API enforces the same permissions.
  const items = visibleNavigation(user.permissions)

  return (
    <aside className={`sidebar${open ? ' sidebar--open' : ''}`}>
      <nav aria-label="Main navigation">
        <ul className="nav">
          {items.map((item) => {
            const Icon = item.icon
            const childActive = item.children?.some((c) => c.key === activeKey) ?? false
            const isActive = item.key === activeKey
            const isExpanded = expanded[item.key] ?? childActive

            return (
              <li key={item.key}>
                <button
                  type="button"
                  className={`nav__item${isActive ? ' nav__item--active' : ''}${childActive ? ' nav__item--parent-active' : ''}`}
                  aria-current={isActive ? 'page' : undefined}
                  aria-expanded={item.children ? isExpanded : undefined}
                  onClick={() =>
                    item.children
                      ? setExpanded((prev) => ({ ...prev, [item.key]: !isExpanded }))
                      : onNavigate(item.key)
                  }
                >
                  <Icon className="nav__icon" size={18} aria-hidden="true" />
                  <span className="nav__label">{item.label}</span>
                  {item.children &&
                    (isExpanded ? (
                      <ChevronDown className="nav__chevron" size={16} aria-hidden="true" />
                    ) : (
                      <ChevronRight className="nav__chevron" size={16} aria-hidden="true" />
                    ))}
                </button>

                {item.children && isExpanded && (
                  <ul className="nav__children">
                    {item.children.map((child) => (
                      <li key={child.key}>
                        <button
                          type="button"
                          className={`nav__child${child.key === activeKey ? ' nav__child--active' : ''}`}
                          aria-current={child.key === activeKey ? 'page' : undefined}
                          onClick={() => onNavigate(child.key)}
                        >
                          {child.label}
                        </button>
                      </li>
                    ))}
                  </ul>
                )}
              </li>
            )
          })}
        </ul>
      </nav>

      {/* Quick Access lives on the dashboard, so it needs the dashboard. */}
      {hasPermission(user.permissions, Permission.DashboardView) && (
        <div className="sidebar__footer">
          <button type="button" className="sidebar__quick" onClick={onQuickAccess}>
            <Zap size={16} aria-hidden="true" />
            Quick Access
          </button>
        </div>
      )}
    </aside>
  )
}
