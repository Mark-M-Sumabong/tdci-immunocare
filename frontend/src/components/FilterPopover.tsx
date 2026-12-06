import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
import { SlidersHorizontal } from 'lucide-react'
import './FilterPopover.css'

type FilterPopoverProps = {
  /** The button's text, e.g. "Filters". */
  label: string
  /** The panel's heading, e.g. "Filter clinics". */
  title: string
  /** How many filters are applied; shown as a badge on the button when above 0. */
  activeCount?: number
  /** Read to screen readers with the button, e.g. "2 filters applied". */
  activeCountText?: string
  /** The filter fields. */
  children: ReactNode
  /** Shows a button that clears every filter. */
  onClear?: () => void
  clearLabel?: string
  /** The button that closes the panel, e.g. "Done". */
  doneLabel: string
  /** Which edge of the button the panel lines up with (default the end, for a button on the right). */
  align?: 'start' | 'end'
  className?: string
}

/**
 * A button that opens a small panel of filters under it (not modal: the page stays usable). Opening moves the focus
 * into the panel; Escape, Done or a click outside closes it and returns the focus to the button. The filters apply as
 * they change: the panel only holds them. Every visible text comes from the caller (translated).
 */
export function FilterPopover({
  label,
  title,
  activeCount = 0,
  activeCountText,
  children,
  onClear,
  clearLabel,
  doneLabel,
  align = 'end',
  className,
}: FilterPopoverProps) {
  const [open, setOpen] = useState(false)
  const wrapper = useRef<HTMLDivElement>(null)
  const trigger = useRef<HTMLButtonElement>(null)
  const panel = useRef<HTMLDivElement>(null)
  const panelId = useId()
  const titleId = useId()

  const close = (returnFocus: boolean) => {
    setOpen(false)
    if (returnFocus) {
      trigger.current?.focus()
    }
  }

  useEffect(() => {
    if (!open) {
      return
    }

    // Focus the first field (or the panel itself) once it is shown.
    const first = panel.current?.querySelector<HTMLElement>('input, select, textarea, button, [tabindex]:not([tabindex="-1"])')
    ;(first ?? panel.current)?.focus()

    const onPointerDown = (event: PointerEvent) => {
      if (!wrapper.current?.contains(event.target as Node)) {
        setOpen(false)
      }
    }

    document.addEventListener('pointerdown', onPointerDown)
    return () => document.removeEventListener('pointerdown', onPointerDown)
  }, [open])

  return (
    <div
      ref={wrapper}
      className={`filter-popover${className ? ` ${className}` : ''}`}
      onKeyDown={(event) => {
        if (open && event.key === 'Escape') {
          event.preventDefault()
          event.stopPropagation()
          close(true)
        }
      }}
      onBlur={(event) => {
        // Tabbing out of the panel closes it; focus moving within it doesn't.
        if (open && event.relatedTarget && !wrapper.current?.contains(event.relatedTarget as Node)) {
          setOpen(false)
        }
      }}
    >
      <button
        ref={trigger}
        type="button"
        className={`filter-popover__trigger${activeCount > 0 ? ' filter-popover__trigger--active' : ''}`}
        aria-haspopup="dialog"
        aria-expanded={open}
        aria-controls={open ? panelId : undefined}
        onClick={() => (open ? close(false) : setOpen(true))}
      >
        <SlidersHorizontal size={15} aria-hidden="true" />
        {label}
        {activeCount > 0 ? (
          <span className="filter-popover__badge" aria-hidden={activeCountText ? true : undefined}>
            {activeCount}
          </span>
        ) : null}
        {activeCount > 0 && activeCountText ? <span className="visually-hidden">{activeCountText}</span> : null}
      </button>
      {open ? (
        <div
          ref={panel}
          id={panelId}
          role="dialog"
          aria-labelledby={titleId}
          tabIndex={-1}
          className={`filter-popover__panel filter-popover__panel--${align}`}
        >
          <h3 id={titleId} className="filter-popover__title">
            {title}
          </h3>
          <div className="filter-popover__body">{children}</div>
          <div className="filter-popover__actions">
            {onClear && clearLabel ? (
              <button type="button" className="button button--small" onClick={onClear} disabled={activeCount === 0}>
                {clearLabel}
              </button>
            ) : null}
            <button type="button" className="button button--primary button--small" onClick={() => close(true)}>
              {doneLabel}
            </button>
          </div>
        </div>
      ) : null}
    </div>
  )
}
