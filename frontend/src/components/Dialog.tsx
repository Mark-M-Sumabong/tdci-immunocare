import { useEffect, useId, useRef, type ReactNode } from 'react'
import './Dialog.css'

type DialogProps = {
  title: string
  onClose: () => void
  children: ReactNode
  /** Buttons for the footer, e.g. Cancel and Save. */
  actions: ReactNode
  /** "wide" for content that needs room, e.g. a file preview (default 520px). */
  size?: 'default' | 'wide'
}

/**
 * A modal dialog on the browser's own <dialog> element: it keeps keyboard focus inside, closes on Escape,
 * and hides the page behind it from screen readers. Render it to open it; unmount it to close it.
 */
export function Dialog({ title, onClose, children, actions, size = 'default' }: DialogProps) {
  const dialog = useRef<HTMLDialogElement>(null)
  const titleId = useId()

  useEffect(() => {
    const element = dialog.current
    element?.showModal()
    return () => element?.close()
  }, [])

  return (
    <dialog
      ref={dialog}
      className={size === 'wide' ? 'dialog dialog--wide' : 'dialog'}
      aria-labelledby={titleId}
      onCancel={(event) => {
        // A file picker inside, closed without choosing, sends the same event.
        if (event.target !== event.currentTarget) return
        // Escape: let React decide (unmounting closes the dialog).
        event.preventDefault()
        onClose()
      }}
    >
      <h2 id={titleId} className="dialog__title">
        {title}
      </h2>
      <div className="dialog__body">{children}</div>
      <div className="dialog__actions">{actions}</div>
    </dialog>
  )
}
