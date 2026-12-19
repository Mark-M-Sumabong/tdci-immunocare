import type { ReactNode } from 'react'
import { StatusBadge, type StatusTone } from './StatusBadge'
import './CountdownCard.css'

type CountdownCardProps = {
  /** What is counted, e.g. "Time remaining"; names the card for screen readers too. */
  title: string
  /** The figure, already formatted, e.g. "4.5"; null shows only the message. */
  value: string | null
  /** What the figure is, e.g. "working days left" or "working days overdue". */
  unit?: string
  /** Shown instead of a figure, or under it, e.g. "Starts at approval" or "Due Tue, 15 Dec 2026". */
  caption?: ReactNode
  /** The state as a badge (text and tone): the colour is never the only cue. */
  status?: { label: string; tone: StatusTone }
  /** The accent along the card's edge; follows the status by default. */
  tone?: StatusTone
}

/**
 * A single countdown figure: "4.5 working days left", with its state and a caption. The figure stays in the text
 * colour; only the card's edge and the badge carry the tone. Every text comes from the caller (translated), so the
 * card knows nothing about SLAs.
 */
export function CountdownCard({ title, value, unit, caption, status, tone }: CountdownCardProps) {
  const accent = tone ?? status?.tone ?? 'neutral'
  return (
    <section className={`countdown-card countdown-card--${accent}`} aria-label={title}>
      <header className="countdown-card__header">
        <h3 className="countdown-card__title">{title}</h3>
        {status ? <StatusBadge label={status.label} tone={status.tone} /> : null}
      </header>
      {value !== null ? (
        <p className="countdown-card__figure">
          <span className="countdown-card__value">{value}</span>
          {unit ? <span className="countdown-card__unit">{unit}</span> : null}
        </p>
      ) : null}
      {caption ? <p className="countdown-card__caption">{caption}</p> : null}
    </section>
  )
}
