import { useEffect, useId, useRef, type ReactNode } from 'react'
import { X } from 'lucide-react'
import { useMediaQuery } from '../hooks/useMediaQuery.ts'
import './DetailPanel.css'

type DetailPanelProps = {
  title: string
  /** A line under the title, e.g. the clinic's city. */
  subtitle?: string
  onClose: () => void
  /** The close button's accessible name, e.g. "Close details". */
  closeLabel: string
  children: ReactNode
  /** Buttons at the bottom, e.g. "Select this clinic". */
  actions?: ReactNode
  /** Below this width the panel is a drawer over the page (default: where the page's right rail stacks). */
  drawerQuery?: string
  className?: string
}

/**
 * Details of one item beside the content. Render it to open it; unmount it to close it. On wide screens it is a
 * panel in the page: opening moves the focus to its title, and Escape inside it closes it. On narrow screens it is a
 * drawer on the browser's own modal <dialog> (focus kept inside, Escape closes, the page behind hidden from screen
 * readers). Either way the focus goes back to where it was when the panel closes. Every visible text comes from the
 * caller (translated).
 */
export function DetailPanel({
  title,
  subtitle,
  onClose,
  closeLabel,
  children,
  actions,
  drawerQuery = '(max-width: 1100px)',
  className,
}: DetailPanelProps) {
  const drawer = useMediaQuery(drawerQuery)
  const titleId = useId()
  const heading = useRef<HTMLHeadingElement>(null)
  const dialog = useRef<HTMLDialogElement>(null)

  // Remember where the focus was, and put it back when the panel closes.
  useEffect(() => {
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null
    return () => {
      if (previous?.isConnected) {
        previous.focus()
      }
    }
  }, [])

  useEffect(() => {
    if (drawer) {
      const element = dialog.current
      element?.showModal()
      return () => element?.close()
    }

    heading.current?.focus()
    return undefined
  }, [drawer])

  const content = (
    <>
      <header className="detail-panel__header">
        <div className="detail-panel__heading">
          <h2 ref={heading} id={titleId} className="detail-panel__title" tabIndex={-1}>
            {title}
          </h2>
          {subtitle ? <p className="detail-panel__subtitle">{subtitle}</p> : null}
        </div>
        <button type="button" className="detail-panel__close" aria-label={closeLabel} onClick={onClose}>
          <X size={18} aria-hidden="true" />
        </button>
      </header>
      <div className="detail-panel__body">{children}</div>
      {actions ? <div className="detail-panel__actions">{actions}</div> : null}
    </>
  )

  const classes = `detail-panel${drawer ? ' detail-panel--drawer' : ''}${className ? ` ${className}` : ''}`
  if (drawer) {
    return (
      <dialog
        ref={dialog}
        className={classes}
        aria-labelledby={titleId}
        onCancel={(event) => {
          // Escape: let React decide (unmounting closes the drawer).
          event.preventDefault()
          onClose()
        }}
      >
        {content}
      </dialog>
    )
  }

  return (
    <aside
      className={classes}
      aria-labelledby={titleId}
      onKeyDown={(event) => {
        if (event.key === 'Escape') {
          event.preventDefault()
          onClose()
        }
      }}
    >
      {content}
    </aside>
  )
}
