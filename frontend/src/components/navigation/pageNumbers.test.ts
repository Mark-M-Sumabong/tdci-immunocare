import { describe, expect, it } from 'vitest'
import { pageNumbers } from './pageNumbers.ts'

describe('pageNumbers', () => {
  it('offers every page while they fit', () => {
    expect(pageNumbers(1, 1)).toEqual([1])
    expect(pageNumbers(3, 7)).toEqual([1, 2, 3, 4, 5, 6, 7])
  })

  it('leaves out pages at one side or both', () => {
    expect(pageNumbers(1, 25)).toEqual([1, 2, 3, 4, 5, 'gap', 25])
    expect(pageNumbers(4, 25)).toEqual([1, 2, 3, 4, 5, 'gap', 25])
    expect(pageNumbers(5, 25)).toEqual([1, 'gap', 4, 5, 6, 'gap', 25])
    expect(pageNumbers(22, 25)).toEqual([1, 'gap', 21, 22, 23, 24, 25])
  })

  it('always has the current page, seven places at most, and no gap standing for one page', () => {
    for (let count = 1; count <= 30; count += 1) {
      for (let page = 1; page <= count; page += 1) {
        const slots = pageNumbers(page, count)
        expect(slots).toContain(page)
        expect(slots.length).toBeLessThanOrEqual(7)
        slots.forEach((slot, index) => {
          if (slot === 'gap') {
            expect(Number(slots[index + 1]) - Number(slots[index - 1])).toBeGreaterThan(2)
          }
        })
      }
    }
  })

  it('keeps a page outside the list inside it', () => {
    expect(pageNumbers(99, 3)).toEqual([1, 2, 3])
    expect(pageNumbers(0, 0)).toEqual([1])
  })
})
