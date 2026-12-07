import type { ReactNode } from 'react'
import { Check, X } from 'lucide-react'
import './VerticalTimeline.css'

/** `stopped` marks where a workflow ended early, e.g. a rejected or cancelled request. */
export type TimelineState = 'completed' | 'current' | 'upcoming' | 'stopped'

/** One milestone. Every visible text comes from the caller (translated). */
export type VerticalTimelineItem = {
  /** Unique within the timeline (React key), e.g. the API's milestone key. */
  id: string
  label: string
  state: TimelineState
  /** A second line, e.g. what the milestone means or who acts next. */
  description?: string
  /** When it happened, already formatted (e.g. "7 Dec 2026, 9:30 AM"); shown for any state that has one. */
  time?: ReactNode
}

type VerticalTimelineProps = {
  items: readonly VerticalTimelineItem[]
  /** What screen readers hear for each state, e.g. { completed: 'completed', current: 'in progress', upcoming: 'not started' }. */
  stateText: Record<Exclude<TimelineState, 'stopped'>, string> & { stopped?: string }
  /** Names the list when no visible heading does (or use labelledBy). */
  label?: string
  labelledBy?: string
  className?: string
}

/**
 * Milestones down the page, joined by a line: completed (check), current (highlighted, aria-current="step"), stopped
 * (a cross, also aria-current="step") and upcoming (hollow). The state is spelled out for screen readers, so it never
 * depends on colour or shape alone.
 */
export function VerticalTimeline({ items, stateText, label, labelledBy, className }: VerticalTimelineProps) {
  return (
    <ol
      className={`vertical-timeline${className ? ` ${className}` : ''}`}
      aria-label={labelledBy ? undefined : label}
      aria-labelledby={labelledBy}
    >
      {items.map((item, index) => (
        <li
          key={item.id}
          className={`vertical-timeline__item vertical-timeline__item--${item.state}`}
          aria-current={item.state === 'current' || item.state === 'stopped' ? 'step' : undefined}
        >
          <span className="vertical-timeline__marker" aria-hidden="true">
            {item.state === 'completed' ? (
              <Check size={12} strokeWidth={3} />
            ) : item.state === 'stopped' ? (
              <X size={12} strokeWidth={3} />
            ) : (
              index + 1
            )}
          </span>
          <span className="vertical-timeline__content">
            <span className="vertical-timeline__label">
              {item.label}
              {stateText[item.state] ? <span className="visually-hidden"> ({stateText[item.state]})</span> : null}
            </span>
            {item.description ? <span className="vertical-timeline__description">{item.description}</span> : null}
            {item.time ? <span className="vertical-timeline__time">{item.time}</span> : null}
          </span>
        </li>
      ))}
    </ol>
  )
}
