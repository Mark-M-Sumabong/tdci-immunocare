import {
  ChartColumn,
  ChevronRight,
  FilePlus,
  FolderHeart,
  Hospital,
  Plane,
  ShieldCheck,
  Stethoscope,
  Zap,
  type LucideIcon,
} from 'lucide-react'
import { useEffect, useRef } from 'react'
import { useSession } from '../../auth/sessionContext.ts'
import { canOpen } from '../../layouts/navigation.ts'
import './QuickAccess.css'

type Shortcut = {
  label: string
  /** Navigation key of the page it opens (see layouts/navigation.ts). */
  target: string
  icon: LucideIcon
}

const shortcuts: Shortcut[] = [
  { label: 'Create Medical Request', target: 'medical-requests/create', icon: FilePlus },
  { label: 'Crew Medical Records', target: 'crew-records/all', icon: FolderHeart },
  { label: 'Clinic Directory & Contracts', target: 'clinics', icon: Hospital },
  { label: 'PEME Management', target: 'peme', icon: Stethoscope },
  { label: 'Medical Compliance', target: 'peme', icon: ShieldCheck },
  { label: 'Deployment Readiness', target: 'workforce', icon: Plane },
  { label: 'Reports & Analytics', target: 'reports', icon: ChartColumn },
]

type QuickAccessProps = {
  onNavigate: (key: string) => void
  /**
   * Changes each time the sidebar's Quick Access button is used (0 = never).
   * When it changes, or the bar appears while it is above 0, the bar scrolls into view and takes focus.
   */
  focusRequest: number
  className?: string
}

/** "Quick Access": shortcut buttons to the most used pages. */
export function QuickAccess({ onNavigate, focusRequest, className }: QuickAccessProps) {
  const { user } = useSession()
  const barRef = useRef<HTMLElement>(null)
  // Only shortcuts to pages this user may open.
  const allowed = shortcuts.filter((shortcut) => canOpen(user.permissions, shortcut.target))

  useEffect(() => {
    if (focusRequest === 0) return
    // Animate the scroll unless the user has asked their system to reduce motion.
    const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    barRef.current?.scrollIntoView({ behavior: reduceMotion ? 'auto' : 'smooth', block: 'center' })
    barRef.current?.focus({ preventScroll: true })
  }, [focusRequest])

  return (
    <section
      ref={barRef}
      id="quick-access"
      tabIndex={-1}
      className={`quick${className ? ` ${className}` : ''}`}
      aria-labelledby="quick-access-title"
    >
      <h2 id="quick-access-title" className="quick__title">
        <Zap size={16} aria-hidden="true" />
        Quick Access
        <ChevronRight size={16} aria-hidden="true" />
      </h2>
      <ul className="quick__list">
        {allowed.map((shortcut) => {
          const Icon = shortcut.icon
          return (
            <li key={shortcut.label}>
              <button type="button" className="quick__tile" onClick={() => onNavigate(shortcut.target)}>
                <Icon className="quick__icon" size={22} strokeWidth={1.75} aria-hidden="true" />
                <span>{shortcut.label}</span>
              </button>
            </li>
          )
        })}
      </ul>
    </section>
  )
}
