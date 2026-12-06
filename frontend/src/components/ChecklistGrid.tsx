import type { CSSProperties } from 'react'
import { CircleCheck } from 'lucide-react'
import './ChecklistGrid.css'

/** One line of a checklist. Every visible text comes from the caller (translated). */
export type ChecklistItem = {
  /** Unique within the list (React key). */
  id: string
  label: string
  /** A short tag after the label, e.g. "If required" for a conditional inclusion. */
  tag?: string
}

type ChecklistGridProps = {
  items: readonly ChecklistItem[]
  /** Names the list for screen readers when no visible heading does (or use labelledBy). */
  label?: string
  /** The id of a visible heading that names the list. */
  labelledBy?: string
  /** Columns on wide screens (default 2); a single column on narrow screens. */
  columns?: number
  className?: string
}

/**
 * A read-only list of what something includes, each line with a check icon and an optional tag (e.g. a package's
 * inclusions, or a recommendation's highlights). A real list, so screen readers announce the number of items; the
 * icon is decoration and the tag is read as part of the line.
 */
export function ChecklistGrid({ items, label, labelledBy, columns = 2, className }: ChecklistGridProps) {
  return (
    <ul
      className={`checklist-grid${className ? ` ${className}` : ''}`}
      style={{ '--checklist-columns': columns } as CSSProperties}
      aria-label={labelledBy ? undefined : label}
      aria-labelledby={labelledBy}
    >
      {items.map((item) => (
        <li key={item.id} className="checklist-grid__item">
          <CircleCheck className="checklist-grid__icon" size={16} aria-hidden="true" />
          <span className="checklist-grid__label">
            {item.label}
            {item.tag ? (
              <>
                {' '}
                <span className="checklist-grid__tag">{item.tag}</span>
              </>
            ) : null}
          </span>
        </li>
      ))}
    </ul>
  )
}
