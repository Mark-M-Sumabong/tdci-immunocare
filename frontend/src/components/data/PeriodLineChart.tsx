import { useId, useLayoutEffect, useRef, useState } from 'react'
import { runPath, trendGeometry, type ChartSize, type PlottedPoint } from './trendChartGeometry.ts'
import './TrendLineChart.css'
import './PeriodLineChart.css'

export type ChartPeriod = {
  /** In full, for the tooltip and screen readers, e.g. "Jan 2027 so far". */
  label: string
  /** Under the axis, e.g. "Jan 27". */
  short: string
  /** Still running: its value will change, so the line to it is dashed and its marker hollow. */
  unfinished?: boolean
}

export type ChartSeries = { id: string; label: string; /** One per period; null is a gap. */ values: readonly (number | null)[]; /** The values as text, when the numbers only say where to draw, e.g. exact amounts. */ texts?: readonly string[] }

type PeriodLineChartProps = {
  /** Oldest first. */
  periods: readonly ChartPeriod[]
  /** One or two: a third would need a marker of its own. */
  series: readonly [ChartSeries] | readonly [ChartSeries, ChartSeries]
  /** Names the chart for screen readers. */
  title: string
  format: (value: number) => string
  /** Said where there is no value. */
  gapText: string
  max: number
  ticks: readonly number[]
  /** A level to compare with, drawn as a dashed line over the whole width, e.g. "Target 95%". */
  target?: { value: number; label: string }
  /** The legend's entry for an unfinished period. */
  unfinishedText: string
}

const HEIGHT = 220
const START_WIDTH = 640
/** What one label under the axis needs. */
const LABEL_WIDTH = 50
/** Markers, and smaller ones where months are so close that those would touch. */
const MARKER = 4.5
const SMALL_MARKER = 2.5

/**
 * One or two series over up to 25 periods, as lines against one axis. It is drawn at the size it has on the page, so its
 * text stays readable on a phone; labels under the axis are left out when they wouldn't fit. Hover or keyboard focus on a
 * period shows its values. The numbers as a table are the caller's.
 */
export function PeriodLineChart({ periods, series, title, format, gapText, max, ticks, target, unfinishedText }: PeriodLineChartProps) {
  const frame = useRef<HTMLDivElement>(null)
  const [width, setWidth] = useState(START_WIDTH)
  const [active, setActive] = useState<number | null>(null)
  const titleId = useId()

  useLayoutEffect(() => {
    const element = frame.current
    if (!element) return
    const measure = () => setWidth(Math.max(240, Math.round(element.clientWidth)))
    measure()
    const observer = new ResizeObserver(measure)
    observer.observe(element)
    return () => observer.disconnect()
  }, [])

  const size: ChartSize = { width, height: HEIGHT, top: 14, right: 24, bottom: 28, left: 48 }
  const valueText = (value: number | null) => (value === null ? gapText : format(value))
  const lines = series.map(({ id, label, values, texts }) => ({
    id,
    label,
    textAt: (index: number) => texts?.[index] ?? valueText(values[index] ?? null),
    geometry: trendGeometry(
      periods.map((period, index) => ({ label: period.short, value: values[index] ?? null })),
      0,
      max,
      ticks,
      size,
    ),
  }))
  const { points, bands, plotLeft, plotRight, plotTop, plotBottom, ticks: gridlines } = lines[0].geometry
  const every = Math.max(1, Math.ceil(periods.length / Math.max(1, Math.floor((plotRight - plotLeft) / LABEL_WIDTH))))
  const markerSize = points.length > 1 && points[1].x - points[0].x < 16 ? SMALL_MARKER : MARKER
  const targetY = target ? trendGeometry([], 0, max, [target.value], size).ticks[0].y : null
  const shown = active === null ? undefined : periods[active]
  const unfinished = (point: PlottedPoint) => periods[point.index].unfinished === true

  return (
    <figure className="trend-chart period-chart" aria-labelledby={titleId}>
      <figcaption id={titleId} className="visually-hidden">
        {title}
      </figcaption>
      <ul className="period-chart__legend" aria-hidden="true">
        {lines.map(({ id, label }, index) => (
          <li key={id}>
            <svg width="26" height="12">
              <line className={`period-chart__line period-chart__line--${index + 1}`} x1="1" x2="25" y1="6" y2="6" />
              <Marker index={index} x={13} y={6} size={MARKER} />
            </svg>
            {label}
          </li>
        ))}
        {target ? (
          <li>
            <svg width="26" height="12">
              <line className="period-chart__target" x1="1" x2="25" y1="6" y2="6" />
            </svg>
            {target.label}
          </li>
        ) : null}
        {periods.some((period) => period.unfinished) ? (
          <li>
            <svg width="14" height="12">
              <circle className="period-chart__hollow" cx="7" cy="6" r="4" />
            </svg>
            {unfinishedText}
          </li>
        ) : null}
      </ul>
      <div className="trend-chart__frame" ref={frame}>
        <svg className="trend-chart__svg" viewBox={`0 0 ${width} ${HEIGHT}`} role="group" aria-labelledby={titleId} onPointerLeave={() => setActive(null)}>
          <g aria-hidden="true">
            {gridlines.map((tick) => (
              <g key={tick.value}>
                <line className="trend-chart__grid" x1={plotLeft} x2={plotRight} y1={tick.y} y2={tick.y} />
                <text className="trend-chart__tick" x={plotLeft - 8} y={tick.y} dy="0.32em" textAnchor="end">
                  {format(tick.value)}
                </text>
              </g>
            ))}
            {points.map((point) =>
              // Counted from the end, so the latest month always has its label.
              (points.length - 1 - point.index) % every === 0 ? (
                <text key={point.index} className="trend-chart__period" x={point.x} y={HEIGHT - 8} textAnchor="middle">
                  {point.label}
                </text>
              ) : null,
            )}
            {active !== null && shown ? <line className="trend-chart__crosshair" x1={points[active].x} x2={points[active].x} y1={plotTop} y2={plotBottom} /> : null}
            {targetY === null ? null : <line className="period-chart__target" x1={plotLeft} x2={plotRight} y1={targetY} y2={targetY} />}
            {lines.map(({ id, geometry }, index) => (
              <g key={id}>
                {geometry.runs.map((run) => {
                  const last = run[run.length - 1]
                  const finished = unfinished(last) ? run.slice(0, -1) : run
                  const classes = `period-chart__line period-chart__line--${index + 1}`
                  return (
                    <g key={run[0].index}>
                      {finished.length > 1 ? <path className={classes} d={runPath(finished)} /> : null}
                      {unfinished(last) && finished.length > 0 ? <path className={`${classes} period-chart__line--unfinished`} d={runPath(run.slice(-2))} /> : null}
                    </g>
                  )
                })}
                {geometry.points.map((point) =>
                  point.y === null ? null : <Marker key={point.index} index={index} x={point.x} y={point.y} size={markerSize} hollow={unfinished(point)} />,
                )}
              </g>
            ))}
          </g>
          {points.map(({ index }) => (
            <rect
              key={index}
              className="trend-chart__hit"
              x={bands[index].x}
              y={plotTop - 8}
              width={bands[index].width}
              height={plotBottom - plotTop + 16}
              tabIndex={0}
              role="img"
              aria-label={`${periods[index].label}: ${lines.map(({ label, textAt }) => `${label} ${textAt(index)}`).join(', ')}`}
              onPointerEnter={() => setActive(index)}
              onFocus={() => setActive(index)}
              onBlur={() => setActive(null)}
            />
          ))}
        </svg>
        {active !== null && shown ? (
          <div
            className={`period-chart__tooltip${points[active].x > width / 2 ? ' period-chart__tooltip--before' : ''}`}
            style={{ left: `${(points[active].x / width) * 100}%` }}
            aria-hidden="true"
          >
            <span>{shown.label}</span>
            {lines.map(({ id, label, textAt }) => (
              <span key={id}>
                {label} <strong>{textAt(active)}</strong>
              </span>
            ))}
          </div>
        ) : null}
      </div>
    </figure>
  )
}

/** A dot for the first series and a square for the second, so the two differ without their colour. */
function Marker({ index, x, y, size, hollow = false }: { index: number; x: number; y: number; size: number; hollow?: boolean }) {
  // A small one goes without its ring, which would leave nothing of it.
  const classes = `period-chart__marker period-chart__marker--${index + 1}${hollow ? ' period-chart__marker--hollow' : size < MARKER ? ' period-chart__marker--small' : ''}`
  return index === 0 ? <circle className={classes} cx={x} cy={y} r={size} /> : <rect className={classes} x={x - size} y={y - size} width={size * 2} height={size * 2} />
}
