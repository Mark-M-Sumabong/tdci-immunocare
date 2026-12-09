import { Minus, TrendingDown, TrendingUp } from 'lucide-react'
import './DeltaIndicator.css'

/** Whether the difference is good, bad or none; the caller decides (fewer days is better for a turnaround). */
export type DeltaDirection = 'better' | 'worse' | 'even'

type DeltaIndicatorProps = {
  /** The signed amount as text (translated), e.g. "-0.4 day". */
  value: string
  /** What it means, e.g. "13% faster", "20% slower" or "on target". */
  label: string
  direction: DeltaDirection
  className?: string
}

const ICONS = { better: TrendingDown, worse: TrendingUp, even: Minus } as const

/**
 * A signed difference against a target, e.g. "-0.4 day (13% faster)". Green with a down arrow when better, red with
 * an up arrow when worse, grey when even: the label always says which, so colour is never the only cue.
 */
export function DeltaIndicator({ value, label, direction, className }: DeltaIndicatorProps) {
  const Icon = ICONS[direction]
  return (
    <span className={`delta-indicator delta-indicator--${direction}${className ? ` ${className}` : ''}`}>
      <Icon className="delta-indicator__icon" size={16} aria-hidden="true" />
      <span>
        {value} <span className="delta-indicator__label">({label})</span>
      </span>
    </span>
  )
}
