import { CircleCheck, RotateCw, Target, TriangleExclamationPoint, UsersRound, type LucideIcon } from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import { formatCount, formatOneDecimal, formatShare, percentOf } from '../../utils/format.ts'
import type { DashboardSummary } from './dashboardSummary.ts'
import './ReadinessDonut.css'

type Segment = {
  key: 'ready' | 'in-process' | 'for-action'
  label: string
  count: number
  icon: LucideIcon
}

/** Gap between donut segments, in percent of the ring. */
const SEGMENT_GAP = 0.8

type ReadinessDonutProps = {
  summary: DashboardSummary
  className?: string
}

/** "Crew Medical Readiness": donut of ready / in process / for action, with a legend and the target. */
export function ReadinessDonut({ summary, className }: ReadinessDonutProps) {
  const { totalCrew } = summary
  const segments: Segment[] = [
    { key: 'ready', label: 'Ready', count: summary.medicallyReady, icon: CircleCheck },
    { key: 'in-process', label: 'In Process', count: summary.inProcess, icon: RotateCw },
    { key: 'for-action', label: 'For Action', count: summary.forAction, icon: TriangleExclamationPoint },
  ]

  const readyPercent = percentOf(summary.medicallyReady, totalCrew)
  const description =
    `${formatShare(summary.medicallyReady, totalCrew)} of crew medically ready. ` +
    segments.map((s) => `${s.label}: ${formatCount(s.count)}`).join(', ') +
    '.'

  // Each segment is a circle stroke; pathLength=100 lets dash lengths be written as percentages.
  let offset = 0
  const arcs = segments.map((segment) => {
    const percent = percentOf(segment.count, totalCrew) ?? 0
    const length = Math.max(percent - SEGMENT_GAP, 0)
    const arc = { key: segment.key, length, offset }
    offset += percent
    return arc
  })

  return (
    <Panel title="Crew Medical Readiness" icon={<UsersRound size={18} aria-hidden="true" />}
      className={`panel--center-body${className ? ` ${className}` : ''}`}
    >
      <div className="readiness">
        <figure className="readiness__chart">
          <svg viewBox="0 0 120 120" role="img" aria-label={description}>
            <circle className="readiness__track" cx="60" cy="60" r="50" pathLength={100} />
            {arcs.map((arc) =>
              arc.length > 0 ? (
                <circle
                  key={arc.key}
                  className={`readiness__arc readiness__arc--${arc.key}`}
                  cx="60"
                  cy="60"
                  r="50"
                  pathLength={100}
                  strokeDasharray={`${arc.length} ${100 - arc.length}`}
                  strokeDashoffset={-arc.offset}
                />
              ) : null,
            )}
          </svg>
          <figcaption className="readiness__center" aria-hidden="true">
            <span className="readiness__percent">{readyPercent === null ? '—' : `${formatOneDecimal(readyPercent)}%`}</span>
            <span className="readiness__caption">Ready</span>
            <span className="readiness__ratio">
              ({formatCount(summary.medicallyReady)} / {formatCount(totalCrew)})
            </span>
          </figcaption>
        </figure>

        <div className="readiness__side">
          <ul className="readiness__legend">
            {segments.map((segment) => {
              const Icon = segment.icon
              return (
                <li key={segment.key} className={`readiness__row readiness__row--${segment.key}`}>
                  <Icon className="readiness__icon" size={16} aria-hidden="true" />
                  <span className="readiness__label">{segment.label}</span>
                  <span className="readiness__count">{formatCount(segment.count)}</span>
                  <span className="readiness__share">{formatShare(segment.count, totalCrew)}</span>
                </li>
              )
            })}
          </ul>

          <p className="readiness__target">
            <Target size={16} aria-hidden="true" />
            <span className="readiness__target-label">Target Readiness</span>
            <span className="readiness__target-value">≥ {formatCount(summary.readinessTargetPercent)}%</span>
          </p>
        </div>
      </div>
    </Panel>
  )
}
