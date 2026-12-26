import { ArrowDown, ArrowRight, ArrowUp } from 'lucide-react'
import type { ReactNode } from 'react'
import './KpiTile.css'

export type KpiTileTone = 'neutral' | 'info' | 'success' | 'warning' | 'danger'

/** A change against an earlier period. It is neither good nor bad by itself, so it has no colour of its own. */
export type KpiTrend = {
  direction: 'up' | 'down' | 'flat'
  /** The whole text, e.g. "12.5% vs. previous period". */
  text: string
  /** Read before the text, for the arrow, e.g. "Up". */
  spoken: string
}

type KpiTileProps = {
  /** The figure as text, e.g. "248" or "—". */
  value: string
  label: string
  icon?: ReactNode
  tone?: KpiTileTone
  trend?: KpiTrend
  /** Smaller lines under the label. */
  notes?: readonly string[]
  /** Makes the tile a button, e.g. one that filters a list. */
  onClick?: () => void
  /** Whether what the tile applies is applied now (aria-pressed); left out for a button that isn't a toggle. */
  active?: boolean
  /** What clicking does, as the button's description, e.g. "Show these requests". */
  hint?: string
}

const ARROWS = { up: ArrowUp, down: ArrowDown, flat: ArrowRight } as const

/** One figure with its label, an optional change and, with `onClick`, an action. Every text comes from the caller. */
export function KpiTile({ value, label, icon, tone = 'neutral', trend, notes = [], onClick, active, hint }: KpiTileProps) {
  const Arrow = trend ? ARROWS[trend.direction] : null
  const content = (
    <>
      {icon ? (
        <span className="kpi-tile__icon" aria-hidden="true">
          {icon}
        </span>
      ) : null}
      <span className="kpi-tile__text">
        <span className="kpi-tile__value">{value}</span>
        <span className="kpi-tile__label">{label}</span>
        {trend && Arrow ? (
          <span className="kpi-tile__note">
            <Arrow size={12} aria-hidden="true" />
            <span className="visually-hidden">{trend.spoken} </span>
            {trend.text}
          </span>
        ) : null}
        {notes.map((note) => (
          <span key={note} className="kpi-tile__note">
            {note}
          </span>
        ))}
      </span>
    </>
  )
  const classes = `kpi-tile kpi-tile--${tone}${active ? ' kpi-tile--active' : ''}`
  return onClick ? (
    <button type="button" className={`${classes} kpi-tile--button`} aria-pressed={active} title={hint} onClick={onClick}>
      {content}
    </button>
  ) : (
    <div className={classes}>{content}</div>
  )
}
