import { percentTenths } from '../../utils/money.ts'

/** The donut's drawing box and ring, in SVG units. */
export const DONUT = { size: 200, outer: 92, inner: 64 } as const

/** Categorical colour slots, in order (validated light on white, ring wrap included); past them, a neutral grey. */
export const DONUT_SLOTS = 4

export type DonutArc = {
  index: number
  /** 1 to DONUT_SLOTS, or 0 for the neutral colour. Fixed by the slice's place, never cycled. */
  slot: number
  /** The SVG path; null for a 0% slice, which is listed but not drawn. */
  path: string | null
}

const CENTRE = DONUT.size / 2

function point(radius: number, turn: number): string {
  // A quarter turn back, so the first slice starts at twelve o'clock and runs clockwise.
  const angle = (turn - 0.25) * 2 * Math.PI
  return `${(CENTRE + radius * Math.cos(angle)).toFixed(3)} ${(CENTRE + radius * Math.sin(angle)).toFixed(3)}`
}

/** A ring segment from one turn fraction to another (0 to 1). */
function segment(from: number, to: number): string {
  const large = to - from > 0.5 ? 1 : 0
  const { outer, inner } = DONUT
  return [
    `M ${point(outer, from)}`,
    `A ${outer} ${outer} 0 ${large} 1 ${point(outer, to)}`,
    `L ${point(inner, to)}`,
    `A ${inner} ${inner} 0 ${large} 0 ${point(inner, from)}`,
    'Z',
  ].join(' ')
}

/** The whole ring, for a single slice: two halves, as one arc can't draw a full circle. */
function ring(): string {
  const { outer, inner } = DONUT
  return [
    `M ${point(outer, 0)}`,
    `A ${outer} ${outer} 0 1 1 ${point(outer, 0.5)}`,
    `A ${outer} ${outer} 0 1 1 ${point(outer, 0)}`,
    `M ${point(inner, 0)}`,
    `A ${inner} ${inner} 0 1 0 ${point(inner, 0.5)}`,
    `A ${inner} ${inner} 0 1 0 ${point(inner, 0)}`,
    'Z',
  ].join(' ')
}

/**
 * The arcs for slices whose shares the server sent as one-decimal percent strings ("83.3"). The shares are read as
 * whole tenths, and the arcs are sized by their sum, so a total of 99.9% or 100.1% after the server's rounding still
 * closes the ring. Drawing only: nothing here is shown as a figure.
 */
export function donutArcs(percents: readonly string[]): DonutArc[] {
  const tenths = percents.map((p) => Math.max(0, percentTenths(p) ?? 0))
  const total = tenths.reduce((sum, t) => sum + t, 0)
  const drawn = tenths.filter((t) => t > 0).length
  let start = 0
  return tenths.map((t, index) => {
    const slot = index < DONUT_SLOTS ? index + 1 : 0
    if (t === 0 || total === 0) {
      return { index, slot, path: null }
    }
    const end = start + t
    const path = drawn === 1 ? ring() : segment(start / total, end / total)
    start = end
    return { index, slot, path }
  })
}
