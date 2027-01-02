import { Clock } from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import { formatOneDecimal, percentOf } from '../../utils/format.ts'
import type { TurnaroundSummary } from './tatSummary.ts'
import './TurnaroundTime.css'

type TurnaroundTimeProps = {
  tat: TurnaroundSummary
  className?: string
}

/** "3.1" days, or "—" when there is no figure. */
function days(value: number | null): string {
  return value === null ? '—' : formatOneDecimal(value)
}

/** "Medical Process Turnaround Time (TAT)": average days to clearance and the change from the previous window. */
export function TurnaroundTime({ tat, className }: TurnaroundTimeProps) {
  // Change in percent vs. the previous window; fewer days is better.
  const ratio =
    tat.averageDays === null || tat.previousAverageDays === null
      ? null
      : percentOf(tat.averageDays, tat.previousAverageDays)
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
        <div className="tat__main" title={`Requests completed in the last ${tat.windowDays} days`}>
          <p className="tat__value">
            {days(tat.averageDays)} <span className="tat__unit">Days</span>
          </p>
          <p className="tat__caption">
            Average TAT in calendar days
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
            vs. Prior {tat.windowDays} Days
            <br />({days(tat.previousAverageDays)} Days)
          </p>
        </div>
      </div>
    </Panel>
  )
}
