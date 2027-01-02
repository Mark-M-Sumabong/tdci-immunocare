// The geometry of TrendLineChart: pure, so it can be checked on its own.

/** One period: its label and its value, or null when there isn't one (a gap in the line). */
export type TrendPoint = { label: string; value: number | null }

export const CHART = {
  width: 320,
  height: 168,
  top: 20,
  right: 16,
  bottom: 26,
  left: 36,
} as const

/** The drawing area and the room around the plot, in SVG units. */
export type ChartSize = { [side in keyof typeof CHART]: number }

export type PlottedPoint = { index: number; x: number; y: number | null; value: number | null; label: string }

export type TrendGeometry = {
  points: PlottedPoint[]
  /** Runs of neighbouring points with values; a run of one is drawn as a dot only. */
  runs: PlottedPoint[][]
  /** The latest point with a value: the one labelled. */
  latest: PlottedPoint | null
  ticks: { value: number; y: number }[]
  /** Each point's hover band, left edge and width. */
  bands: { x: number; width: number }[]
  plotTop: number
  plotBottom: number
  plotLeft: number
  plotRight: number
}

export function trendGeometry(data: readonly TrendPoint[], min: number, max: number, tickValues: readonly number[], size: ChartSize = CHART): TrendGeometry {
  const plotLeft = size.left
  const plotRight = size.width - size.right
  const plotTop = size.top
  const plotBottom = size.height - size.bottom
  const span = max - min || 1
  const step = data.length > 1 ? (plotRight - plotLeft) / (data.length - 1) : 0
  const xOf = (i: number) => (data.length > 1 ? plotLeft + i * step : (plotLeft + plotRight) / 2)
  const yOf = (value: number) => plotBottom - ((Math.min(Math.max(value, min), max) - min) / span) * (plotBottom - plotTop)

  const points = data.map((p, index) => ({ index, x: xOf(index), y: p.value === null ? null : yOf(p.value), value: p.value, label: p.label }))

  const runs: PlottedPoint[][] = []
  let current: PlottedPoint[] = []
  for (const point of points) {
    if (point.y === null) {
      if (current.length) runs.push(current)
      current = []
    } else {
      current.push(point)
    }
  }
  if (current.length) runs.push(current)

  const latest = [...points].reverse().find((p) => p.y !== null) ?? null
  const half = data.length > 1 ? step / 2 : (plotRight - plotLeft) / 2
  const bands = points.map((p) => {
    const left = Math.max(p.x - half, plotLeft - 8)
    const right = Math.min(p.x + half, plotRight + 8)
    return { x: left, width: right - left }
  })

  return { points, runs, latest, ticks: tickValues.map((value) => ({ value, y: yOf(value) })), bands, plotTop, plotBottom, plotLeft, plotRight }
}

/** An SVG path through a run's points. */
export function runPath(run: readonly PlottedPoint[]): string {
  return run.map((p, i) => `${i === 0 ? 'M' : 'L'}${p.x.toFixed(1)},${(p.y ?? 0).toFixed(1)}`).join(' ')
}
