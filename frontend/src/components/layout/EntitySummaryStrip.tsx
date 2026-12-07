import type { ReactNode } from 'react'
import './EntitySummaryStrip.css'

/** One fact in the strip. Every text comes from the caller (translated). */
export type SummaryItem = {
  id: string
  label: string
  value: ReactNode
  /** A decorative icon before the fact. */
  icon?: ReactNode
  /** A smaller line under the value, e.g. "(5 working days)". */
  secondary?: ReactNode
}

type EntitySummaryStripProps = {
  /** The record's identity at the start, e.g. an avatar, a name and a badge. */
  lead: ReactNode
  items: readonly SummaryItem[]
  /** Names the strip for screen readers, e.g. "Request summary". */
  label: string
  /** Shown under the facts, inside the same card, e.g. a workflow tracker. */
  footer?: ReactNode
  className?: string
}

/**
 * A card across the top of a record's page: who or what it is, then its key facts side by side. The facts are a
 * description list, so each value is read with its label. They wrap onto more rows on narrow screens.
 */
export function EntitySummaryStrip({ lead, items, label, footer, className }: EntitySummaryStripProps) {
  return (
    <section className={`summary-strip${className ? ` ${className}` : ''}`} aria-label={label}>
      <div className="summary-strip__row">
        <div className="summary-strip__lead">{lead}</div>
        <dl className="summary-strip__items">
          {items.map((item) => (
            <div key={item.id} className="summary-strip__item">
              {item.icon ? (
                <span className="summary-strip__icon" aria-hidden="true">
                  {item.icon}
                </span>
              ) : null}
              <div className="summary-strip__text">
                <dt className="summary-strip__label">{item.label}</dt>
                <dd className="summary-strip__value">{item.value}</dd>
                {item.secondary ? <dd className="summary-strip__secondary">{item.secondary}</dd> : null}
              </div>
            </div>
          ))}
        </dl>
      </div>
      {footer ? <div className="summary-strip__footer">{footer}</div> : null}
    </section>
  )
}

type InitialsAvatarProps = {
  /** E.g. "JS". Decorative: the name is always shown next to it. */
  initials: string
  size?: number
}

/** A round placeholder with a person's initials, used where no photo is available. */
export function InitialsAvatar({ initials, size = 56 }: InitialsAvatarProps) {
  return (
    <span className="initials-avatar" style={{ width: size, height: size, fontSize: size * 0.36 }} aria-hidden="true">
      {initials}
    </span>
  )
}
