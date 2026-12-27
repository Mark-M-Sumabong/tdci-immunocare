import { ChartColumnIncreasing } from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import { formatMonth, formatOneDecimal } from '../../utils/format.ts'
import type { ReadinessTrendPoint } from './trendPoints.ts'
import './ReadinessTrend.css'

// Chart drawing area, in SVG units. The SVG scales to the card's width.
const WIDTH = 360
const HEIGHT = 190
const PAD = { top: 22, right: 8, bottom: 24, left: 34 }
const PLOT_W = WIDTH - PAD.left - PAD.right
const PLOT_H = HEIGHT - PAD.top - PAD.bottom

/** Lowest gridline: 10% steps, a little below the smallest value, never below 0. */
function axisMinimum(points: ReadinessTrendPoint[]): number {
  const smallest = Math.min(...points.flatMap((p) => [p.readyPercent, p.targetPercent]))
  return Math.max(0, Math.floor((smallest - 5) / 10) * 10)
}

type ReadinessTrendProps = {
  points: ReadinessTrendPoint[]
  className?: string
}

/** "Medical Readiness Trend": monthly readiness bars with the target as a line. */
export function ReadinessTrend({ points, className }: ReadinessTrendProps) {
  const latestTarget = points.at(-1)?.targetPercent

  return (
    <Panel
      title="Medical Readiness Trend"
      icon={<ChartColumnIncreasing size={18} aria-hidden="true" />}
      className={className}
      action={
        <span className="trend__legend" aria-hidden="true">
          <span className="trend__key trend__key--ready">Ready (%)</span>
          {latestTarget !== undefined && (
            <span className="trend__key trend__key--target">
              Target ({Number.isInteger(latestTarget) ? latestTarget : formatOneDecimal(latestTarget)}%)
            </span>
          )}
        </span>
      }
    >
      {points.length === 0 ? (
        <p className="trend__empty">No readiness data for this period.</p>
      ) : (
        <TrendChart points={points} />
      )}
    </Panel>
  )
}

function TrendChart({ points }: { points: ReadinessTrendPoint[] }) {
  const yMin = axisMinimum(points)
  const yMax = 100
  const y = (percent: number) => PAD.top + PLOT_H * (1 - (Math.min(percent, yMax) - yMin) / (yMax - yMin))
  const gridlines = Array.from({ length: (yMax - yMin) / 10 + 1 }, (_, i) => yMin + i * 10)

  const slot = PLOT_W / points.length
  const barWidth = Math.min(slot * 0.62, 40)
  const centerX = (index: number) => PAD.left + slot * index + slot / 2
  const targetLine = points.map((p, i) => `${centerX(i)},${y(p.targetPercent)}`).join(' ')

  return (
    <div className="trend">
      <svg viewBox={`0 0 ${WIDTH} ${HEIGHT}`} aria-hidden="true">
        {gridlines.map((value) => (
          <g key={value}>
            <line className="trend__grid" x1={PAD.left} x2={WIDTH - PAD.right} y1={y(value)} y2={y(value)} />
            <text className="trend__axis" x={PAD.left - 6} y={y(value)} textAnchor="end" dominantBaseline="middle">
              {value}%
            </text>
          </g>
        ))}

        {points.map((p, i) => (
          <g key={p.month}>
            <rect
              className="trend__bar"
              x={centerX(i) - barWidth / 2}
              y={y(p.readyPercent)}
              width={barWidth}
              height={Math.max(y(yMin) - y(p.readyPercent), 0)}
              rx={3}
            />
            <text className="trend__value" x={centerX(i)} y={y(p.readyPercent) - 5} textAnchor="middle">
              {formatOneDecimal(p.readyPercent)}%
            </text>
            <text className="trend__axis" x={centerX(i)} y={HEIGHT - 6} textAnchor="middle">
              {formatMonth(p.month)}
            </text>
          </g>
        ))}

        <polyline className="trend__target-line" points={targetLine} />
        {points.map((p, i) => (
          <circle key={p.month} className="trend__target-dot" cx={centerX(i)} cy={y(p.targetPercent)} r={3.5} />
        ))}
      </svg>

      {/* The same numbers as a table, for screen readers. */}
      {/* The wrapper is hidden, not the table: a table ignores a 1px width and would widen the page. */}
      <div className="visually-hidden">
        <table>
          <caption>Medical readiness by month</caption>
          <thead>
            <tr>
              <th scope="col">Month</th>
              <th scope="col">Ready</th>
              <th scope="col">Target</th>
            </tr>
          </thead>
          <tbody>
            {points.map((p) => (
              <tr key={p.month}>
                <th scope="row">{formatMonth(p.month)}</th>
                <td>{formatOneDecimal(p.readyPercent)}%</td>
                <td>{formatOneDecimal(p.targetPercent)}%</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}
