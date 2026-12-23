import type { ReactNode } from 'react'
import './IconLabel.css'

type IconLabelProps = {
  /** Decorative: the label says what it is. */
  icon: ReactNode
  label: ReactNode
  /** A second, quieter line, e.g. a role under a name. */
  secondary?: ReactNode
  className?: string
}

/** A table cell's icon and label, e.g. an action and its name; the icon is hidden from screen readers. */
export function IconLabel({ icon, label, secondary, className }: IconLabelProps) {
  return (
    <span className={`icon-label${className ? ` ${className}` : ''}`}>
      <span className="icon-label__icon" aria-hidden="true">
        {icon}
      </span>
      <span className="icon-label__text">
        <span className="icon-label__label">{label}</span>
        {secondary ? <span className="icon-label__secondary">{secondary}</span> : null}
      </span>
    </span>
  )
}
