import { ChevronDown, LogOut } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { useSession } from '../auth/sessionContext.ts'

/** "Alice Reyes" → "AR"; one name → its first two letters. */
function initialsOf(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean)
  if (words.length === 0) {
    return '?'
  }
  const letters = words.length === 1 ? words[0].slice(0, 2) : words[0][0] + words[words.length - 1][0]
  return letters.toUpperCase()
}

/** The signed-in user (name and client) and the Sign out action. */
export function UserMenu() {
  const { user, signOut } = useSession()
  const [open, setOpen] = useState(false)
  const container = useRef<HTMLDivElement>(null)
  const firstItem = useRef<HTMLButtonElement>(null)
  const toggle = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    if (!open) {
      return
    }
    firstItem.current?.focus()

    const onPointerDown = (event: PointerEvent) => {
      if (!container.current?.contains(event.target as Node)) {
        setOpen(false)
      }
    }
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setOpen(false)
        toggle.current?.focus()
      }
    }
    document.addEventListener('pointerdown', onPointerDown)
    document.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('pointerdown', onPointerDown)
      document.removeEventListener('keydown', onKeyDown)
    }
  }, [open])

  return (
    <div className="user-menu" ref={container}>
      <button
        ref={toggle}
        type="button"
        className="user"
        aria-haspopup="menu"
        aria-expanded={open}
        aria-label={`Account menu: ${user.displayName}, ${user.clientName}`}
        onClick={() => setOpen((value) => !value)}
      >
        <span className="user__avatar" aria-hidden="true">
          {initialsOf(user.displayName)}
        </span>
        <span className="user__text" aria-hidden="true">
          <span className="user__name">{user.displayName}</span>
          <span className="user__role">{user.clientName}</span>
        </span>
        <ChevronDown size={16} aria-hidden="true" />
      </button>

      {open && (
        <div className="user-menu__panel" role="menu" aria-label="Account">
          <div className="user-menu__identity" role="presentation">
            <span className="user-menu__name">{user.displayName}</span>
            <span className="user-menu__detail">{user.email}</span>
            <span className="user-menu__detail">{user.clientName}</span>
            <span className="user-menu__detail">{user.roles.length > 0 ? user.roles.join(', ') : 'No role assigned'}</span>
          </div>
          <button ref={firstItem} type="button" role="menuitem" className="user-menu__item" onClick={signOut}>
            <LogOut size={16} aria-hidden="true" />
            Sign out
          </button>
        </div>
      )}
    </div>
  )
}
