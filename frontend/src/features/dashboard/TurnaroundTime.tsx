import { Clock } from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import { formatOneDecimal, percentOf } from '../../utils/format.ts'
import type { TurnaroundSummary } from './tatSummary.ts'
import './TurnaroundTime.css'

type TurnaroundTimeProps = {
  tat: TurnaroundSummary
  className?: string
}

/** "Medical Process Turnaround Time (TAT)": average days to clearance and the change from last period. */
export function TurnaroundTime({ tat, className }: TurnaroundTimeProps) {
  // Change in percent vs. the previous period; fewer days is better.
  const ratio = percentOf(tat.averageDays, tat.previousAverageDays)
  const change = ratio === null ? null : Math.round(ratio - 100)
  const direction = change === null || change === 0 ? 'flat' : change < 0 ? 'down' : 'up'
  const arrow = { down: '▼', up: '▲', flat: '■' }[direction]
  const spoken = { down: 'Down', up: 'Up', flat: 'No change,' }[direction]
  const sign = change !== null && change > 0 ? '+' : change !== null && change < 0 ? '−' : ''

  return (
    <Panel
      title="Medical Process Turnaround Time (TAT)"
      icon={<Clock size={18} aria-hidden="true" />}
      className={`panel--center-body${className ? ` ${className}` : ''}`}
    >
      <div className="tat">
        <div className="tat__main">
          <p className="tat__value">
            {formatOneDecimal(tat.averageDays)} <span className="tat__unit">Days</span>
          </p>
          <p className="tat__caption">
            Average TAT
            <br />
            (Request to Clearance)
          </p>
        </div>

        <div className="tat__compare">
          {change === null ? (
            <p className="tat__change">—</p>
          ) : (
            <p className={`tat__change tat__change--${direction}`}>
              <span aria-hidden="true">{arrow}</span>
              <span className="visually-hidden">{spoken}</span> {sign}
              {Math.abs(change)}%
            </p>
          )}
          <p className="tat__caption">
            vs. Previous Period
            <br />({formatOneDecimal(tat.previousAverageDays)} Days)
          </p>
        </div>
      </div>
    </Panel>
  )
}
