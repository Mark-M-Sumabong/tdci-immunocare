import { describe, expect, it } from 'vitest'
import { DONUT, DONUT_SLOTS, donutArcs } from './donutGeometry.ts'

/** The end point of an arc path's outer edge: the second "A" command's last two numbers are inner; the first's are outer. */
function outerEnd(path: string): [number, number] {
  const arc = path.split('A')[1].trim().split(/\s+/)
  return [Number(arc[5]), Number(arc[6])]
}

describe('donutArcs', () => {
  it('starts at twelve o clock and runs clockwise', () => {
    const [first] = donutArcs(['50.0', '50.0'])
    expect(first.path).toMatch(new RegExp(`^M ${(DONUT.size / 2).toFixed(3)} ${(DONUT.size / 2 - DONUT.outer).toFixed(3)} `))
    const [x, y] = outerEnd(first.path!)
    expect(x).toBeCloseTo(DONUT.size / 2)
    expect(y).toBeCloseTo(DONUT.size / 2 + DONUT.outer)
  })

  it('closes the ring when the server shares add up to 99.9 or 100.1', () => {
    for (const shares of [['33.3', '33.3', '33.3'], ['50.1', '50.0']]) {
      const arcs = donutArcs(shares)
      const [x, y] = outerEnd(arcs[arcs.length - 1].path!)
      expect(x).toBeCloseTo(DONUT.size / 2)
      expect(y).toBeCloseTo(DONUT.size / 2 - DONUT.outer)
    }
  })

  it('uses the large-arc flag only past half the ring', () => {
    const [big, small] = donutArcs(['83.3', '16.7'])
    expect(big.path).toContain(`A ${DONUT.outer} ${DONUT.outer} 0 1 1`)
    expect(small.path).toContain(`A ${DONUT.outer} ${DONUT.outer} 0 0 1`)
  })

  it('lists a 0% part without drawing it', () => {
    const arcs = donutArcs(['83.3', '10.3', '6.4', '0.0'])
    expect(arcs.map((a) => a.path === null)).toEqual([false, false, false, true])
  })

  it('draws a single part as the whole ring', () => {
    const [only, zero] = donutArcs(['100.0', '0.0'])
    expect(only.path!.match(/A /g)).toHaveLength(4)
    expect(zero.path).toBeNull()
  })

  it('draws nothing when every share is zero or unreadable', () => {
    expect(donutArcs(['0.0', 'x']).every((a) => a.path === null)).toBe(true)
  })

  it('gives each place its fixed colour slot, then the neutral one, never cycling', () => {
    const arcs = donutArcs(['20.0', '20.0', '20.0', '20.0', '10.0', '10.0'])
    expect(arcs.map((a) => a.slot)).toEqual([1, 2, 3, 4, 0, 0])
    expect(DONUT_SLOTS).toBe(4)
  })
})
