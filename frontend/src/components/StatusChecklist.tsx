import type { ReactNode } from 'react'
import { CircleCheck, CircleDashed, CircleX, TriangleAlert } from 'lucide-react'
import './StatusChecklist.css'

export type ChecklistStatus = 'passed' | 'warning' | 'failed' | 'pending'

/** One line of a status checklist. Every visible text comes from the caller (translated). */
export type StatusChecklistItem = {
  /** Unique within the list (React key). */
  id: string
  label: string
  status: ChecklistStatus
  /** A second line, e.g. "3 of 4 attached" or why the line failed. */
  detail?: string
  /** Something to do about the line, e.g. an "Edit" link to the step that fixes it. */
  action?: ReactNode
}

type StatusChecklistProps = {
  items: readonly StatusChecklistItem[]
  /** What screen readers hear after each label, e.g. { passed: 'met', failed: 'not met' }; the icons are decoration. */
  statusText: { passed: string; failed: string; warning?: string; pending?: string }
  /** Names the list for screen readers when no visible heading does (or use labelledBy). */
  label?: string
  /** The id of a visible heading that names the list. */
  labelledBy?: string
  className?: string
}

const ICONS = { passed: CircleCheck, warning: TriangleAlert, failed: CircleX, pending: CircleDashed } as const

/**
 * A list of checks, each passed, a warning, failed or still pending (e.g. Step 4's Submission Readiness, or Step 3's schedule
 * checks). The status is shown by an icon and colour and read out as text, so it never depends on colour alone.
 */
export function StatusChecklist({ items, statusText, label, labelledBy, className }: StatusChecklistProps) {
  return (
    <ul
      className={`status-checklist${className ? ` ${className}` : ''}`}
      aria-label={labelledBy ? undefined : label}
      aria-labelledby={labelledBy}
    >
      {items.map((item) => {
        const Icon = ICONS[item.status]
        const spoken = statusText[item.status]
        return (
          <li key={item.id} className={`status-checklist__item status-checklist__item--${item.status}`}>
            <Icon className="status-checklist__icon" size={16} aria-hidden="true" />
            <span className="status-checklist__text">
              <span className="status-checklist__label">
                {item.label}
                {spoken ? <span className="visually-hidden"> ({spoken})</span> : null}
              </span>
              {item.detail ? <span className="status-checklist__detail">{item.detail}</span> : null}
            </span>
            {item.action ? <span className="status-checklist__action">{item.action}</span> : null}
          </li>
        )
      })}
    </ul>
  )
}
