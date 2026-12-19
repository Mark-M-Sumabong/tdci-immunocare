import type { ReactNode } from 'react'
import './MetricList.css'

/** One figure. Every text comes from the caller (translated and formatted). */
export type Metric = {
  id: string
  /** Sentence case, no trailing colon, e.g. "SLA compliance". */
  label: string
  /** The figure, e.g. "91%" or "3.8 days"; for too small a sample, the caller's "Not enough data". */
  value: ReactNode
  /** A short line under the figure, e.g. "34 requests" or "Year to date". */
  hint?: ReactNode
  /** Greys the value out, e.g. when there isn't enough data to show it. */
  muted?: boolean
}

type MetricTileProps = Omit<Metric, 'id'> & { className?: string }

/** A labelled figure: the value leads, the label names it and the hint qualifies it. */
export function MetricTile({ label, value, hint, muted, className }: MetricTileProps) {
  return (
    <div className={`metric-tile${className ? ` ${className}` : ''}`}>
      <dt className="metric-tile__label">{label}</dt>
      <dd className={`metric-tile__value${muted ? ' metric-tile__value--muted' : ''}`}>{value}</dd>
      {hint ? <dd className="metric-tile__hint">{hint}</dd> : null}
    </div>
  )
}

type MetricListProps = {
  metrics: readonly Metric[]
  /** Tiles per row on wide screens; they wrap on narrow ones. */
  columns?: 1 | 2 | 3
  className?: string
}

/** Figures as a description list of tiles, so each value is read with its label. */
export function MetricList({ metrics, columns = 2, className }: MetricListProps) {
  return (
    <dl className={`metric-list metric-list--${columns}${className ? ` ${className}` : ''}`}>
      {metrics.map(({ id, ...metric }) => (
        <MetricTile key={id} {...metric} />
      ))}
    </dl>
  )
}
