import { useId, useState } from 'react'
import { CHART, runPath, trendGeometry, type TrendPoint } from './trendChartGeometry'
import './TrendLineChart.css'

type TrendLineChartProps = {
  /** Oldest first; a null value is a gap (e.g. too few requests that month). */
  points: readonly TrendPoint[]
  /** What is plotted, shown above the chart and naming it for screen readers, e.g. "SLA compliance, last 6 months". */
  title: string
  /** Formats a value for the axis, the label, the tooltip and the table, e.g. 92 → "92%". */
  format: (value: number) => string
  /** Said for a gap in the tooltip and the table, e.g. "Not enough data". */
  gapText: string
  /** The table's column headers (visually hidden; the text alternative). */
  columns: { period: string; value: string }
  min?: number
  max?: number
  ticks?: readonly number[]
}

/**
 * One series over a few periods, drawn as a plain SVG line: a 2px line, ringed dots, hairline gridlines, gaps where a
 * period has no value, and only the latest value labelled. Hover or keyboard focus on a period shows its value; a
 * visually hidden table carries every value for screen readers. Colours come from the page's CSS variables.
 */
export function TrendLineChart({ points, title, format, gapText, columns, min = 0, max = 100, ticks = [0, 50, 100] }: TrendLineChartProps) {
  const titleId = useId()
  const [active, setActive] = useState<number | null>(null)
  const g = trendGeometry(points, min, max, ticks)
  const shown = active === null ? null : g.points[active]
  const latestRight = g.latest !== null && g.latest.x > g.plotRight - 20

  return (
    <figure className="trend-chart">
      <figcaption id={titleId} className="trend-chart__title">
        {title}
      </figcaption>
      <div className="trend-chart__frame">
        <svg
          className="trend-chart__svg"
          viewBox={`0 0 ${CHART.width} ${CHART.height}`}
          role="group"
          aria-labelledby={titleId}
          onPointerLeave={() => setActive(null)}
        >
          <g aria-hidden="true">
            {g.ticks.map((t) => (
              <g key={t.value}>
                <line className="trend-chart__grid" x1={g.plotLeft} x2={g.plotRight} y1={t.y} y2={t.y} />
                <text className="trend-chart__tick" x={g.plotLeft - 6} y={t.y} dy="0.32em" textAnchor="end">
                  {format(t.value)}
                </text>
              </g>
            ))}
            {g.points.map((p) => (
              <text
                key={p.index}
                className={`trend-chart__period${p.value === null ? ' trend-chart__period--gap' : ''}`}
                x={p.x}
                y={CHART.height - 8}
                textAnchor="middle"
              >
                {p.label}
              </text>
            ))}
            {shown ? <line className="trend-chart__crosshair" x1={shown.x} x2={shown.x} y1={g.plotTop} y2={g.plotBottom} /> : null}
            {g.runs.filter((run) => run.length > 1).map((run) => (
              <path key={run[0].index} className="trend-chart__line" d={runPath(run)} />
            ))}
            {g.points.map((p) =>
              p.y === null ? null : (
                <circle key={p.index} className={`trend-chart__dot${active === p.index ? ' trend-chart__dot--active' : ''}`} cx={p.x} cy={p.y} r={4} />
              ),
            )}
            {g.latest && g.latest.value !== null && g.latest.y !== null ? (
              <text
                className="trend-chart__latest"
                x={latestRight ? g.latest.x + 4 : g.latest.x}
                y={g.latest.y - 10}
                textAnchor={latestRight ? 'end' : 'middle'}
              >
                {format(g.latest.value)}
              </text>
            ) : null}
          </g>
          {g.points.map((p) => (
            <rect
              key={p.index}
              className="trend-chart__hit"
              x={g.bands[p.index].x}
              y={g.plotTop - 12}
              width={g.bands[p.index].width}
              height={g.plotBottom - g.plotTop + 24}
              tabIndex={0}
              role="img"
              aria-label={`${p.label}: ${p.value === null ? gapText : format(p.value)}`}
              onPointerEnter={() => setActive(p.index)}
              onFocus={() => setActive(p.index)}
              onBlur={() => setActive(null)}
            />
          ))}
        </svg>
        {shown ? (
          <div
            className="trend-chart__tooltip"
            style={{ left: `${(shown.x / CHART.width) * 100}%`, top: `${(((shown.y ?? g.plotBottom) - 8) / CHART.height) * 100}%` }}
            aria-hidden="true"
          >
            <strong>{shown.value === null ? gapText : format(shown.value)}</strong>
            <span>{shown.label}</span>
          </div>
        ) : null}
      </div>
      {/* The wrapper is hidden, not the table: a table ignores a 1px width and would widen the page. */}
      <div className="visually-hidden">
        <table>
          <caption>{title}</caption>
          <thead>
            <tr>
              <th scope="col">{columns.period}</th>
              <th scope="col">{columns.value}</th>
            </tr>
          </thead>
          <tbody>
            {points.map((p, i) => (
              <tr key={i}>
                <th scope="row">{p.label}</th>
                <td>{p.value === null ? gapText : format(p.value)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </figure>
  )
}
