import { describe, expect, it } from 'vitest'
import { CHART, runPath, trendGeometry, type TrendPoint } from './trendChartGeometry.ts'

const months = (values: (number | null)[]): TrendPoint[] => values.map((value, i) => ({ label: `M${i + 1}`, value }))

// The plot area: x from 36 to 304, y from 20 (top, 100%) to 142 (bottom, 0%).
const LEFT = CHART.left
const RIGHT = CHART.width - CHART.right
const TOP = CHART.top
const BOTTOM = CHART.height - CHART.bottom

describe('trendGeometry', () => {
  it('spreads the points evenly across the plot and scales values from the bottom', () => {
    const g = trendGeometry(months([0, 20, 40, 60, 80, 100]), 0, 100, [0, 50, 100])

    expect(g.points.map((p) => p.x)).toEqual([36, 89.6, 143.2, 196.8, 250.4, 304].map((x) => expect.closeTo(x, 6)))
    expect(g.points[0].y).toBe(BOTTOM)
    expect(g.points[5].y).toBe(TOP)
    expect(g.ticks).toEqual([
      { value: 0, y: BOTTOM },
      { value: 50, y: (TOP + BOTTOM) / 2 },
      { value: 100, y: TOP },
    ])
  })

  it('clamps values outside the scale to its edges', () => {
    const g = trendGeometry(months([120, -5]), 0, 100, [])

    expect(g.points.map((p) => p.y)).toEqual([TOP, BOTTOM])
  })

  it('breaks the line at months without a value, and labels the latest month that has one', () => {
    const g = trendGeometry(months([90, null, 80, 85, null, 70]), 0, 100, [])

    expect(g.runs.map((run) => run.map((p) => p.index))).toEqual([[0], [2, 3], [5]])
    expect(g.latest?.index).toBe(5)
    expect(g.points[1]).toMatchObject({ y: null, value: null, label: 'M2' })
  })

  it('labels the last month with a value when the newest months have none', () => {
    const g = trendGeometry(months([90, 80, null, null]), 0, 100, [])

    expect(g.latest?.index).toBe(1)
  })

  it('has no line and no label when no month has a value', () => {
    const g = trendGeometry(months([null, null, null]), 0, 100, [])

    expect(g.runs).toEqual([])
    expect(g.latest).toBeNull()
  })

  it('centres a single point, with a hover band across the whole plot', () => {
    const g = trendGeometry(months([75]), 0, 100, [])

    expect(g.points[0].x).toBe((LEFT + RIGHT) / 2)
    expect(g.bands).toEqual([{ x: LEFT, width: RIGHT - LEFT }])
  })

  it('gives each point a hover band half-way to its neighbours, reaching a little past the plot at the ends', () => {
    const g = trendGeometry(months([1, 2, 3, 4, 5, 6]), 0, 100, [])
    const step = (RIGHT - LEFT) / 5

    expect(g.bands[0].x).toBe(LEFT - 8)
    expect(g.bands[0].width).toBeCloseTo(8 + step / 2, 6)
    expect(g.bands[1].x).toBeCloseTo(LEFT + step / 2, 6)
    expect(g.bands[1].width).toBeCloseTo(step, 6)
    expect(g.bands[5].x + g.bands[5].width).toBeCloseTo(RIGHT + 8, 6)
  })

  it('does not divide by zero when the scale has no range', () => {
    const g = trendGeometry(months([50, 50]), 50, 50, [50])

    expect(g.points.every((p) => Number.isFinite(p.y))).toBe(true)
    expect(Number.isFinite(g.ticks[0].y)).toBe(true)
  })
})

describe('runPath', () => {
  it('moves to the first point and draws lines to the rest, to one decimal', () => {
    const g = trendGeometry(months([100, 50]), 0, 100, [])

    expect(runPath(g.runs[0])).toBe('M36.0,20.0 L304.0,81.0')
  })

  it('is a single move for a run of one point', () => {
    const g = trendGeometry(months([null, 0]), 0, 100, [])

    expect(runPath(g.runs[0])).toBe('M304.0,142.0')
  })
})
