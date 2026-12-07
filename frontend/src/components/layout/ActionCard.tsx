import type { ReactNode } from 'react'
import './ActionCard.css'

export type ActionCardTone = 'accent' | 'info' | 'warning' | 'danger'

type ActionCardProps = {
  /** The header strip's text, e.g. "Next Action". */
  title: string
  titleIcon?: ReactNode
  /** What has to happen, e.g. "Waiting for approval". */
  heading: string
  description?: ReactNode
  /** Extra content between the description and the actions, e.g. who acts next. */
  children?: ReactNode
  /** Buttons at the bottom. Hidden when printing. */
  actions?: ReactNode
  tone?: ActionCardTone
  className?: string
}

/** A card with a coloured header strip that tells the reader what happens next and offers the matching actions. */
export function ActionCard({
  title,
  titleIcon,
  heading,
  description,
  children,
  actions,
  tone = 'accent',
  className,
}: ActionCardProps) {
  return (
    <section className={`action-card action-card--${tone}${className ? ` ${className}` : ''}`}>
      <h2 className="action-card__header">
        {titleIcon ? (
          <span className="action-card__header-icon" aria-hidden="true">
            {titleIcon}
          </span>
        ) : null}
        {title}
      </h2>
      <div className="action-card__body">
        <p className="action-card__heading">{heading}</p>
        {description ? <div className="action-card__description">{description}</div> : null}
        {children}
        {actions ? <div className="action-card__actions print-hidden">{actions}</div> : null}
      </div>
    </section>
  )
}
