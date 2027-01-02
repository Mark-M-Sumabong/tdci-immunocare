import { describe, expect, it } from 'vitest'
import { lastPageBefore, pageWindow } from './pagination.ts'

describe('pageWindow', () => {
  it('covers each page of a total, the last one partly', () => {
    expect(pageWindow(1, 25, 41)).toEqual({ from: 1, to: 25, pageCount: 2 })
    expect(pageWindow(2, 25, 41)).toEqual({ from: 26, to: 41, pageCount: 2 })
  })

  it('has one empty page for no rows', () => {
    expect(pageWindow(1, 25, 0)).toEqual({ from: 0, to: 0, pageCount: 1 })
  })

  it('covers nothing past the end, and treats odd input safely', () => {
    expect(pageWindow(3, 25, 41)).toEqual({ from: 0, to: 0, pageCount: 2 })
    expect(pageWindow(0, 0, 3)).toEqual({ from: 1, to: 1, pageCount: 3 })
    expect(pageWindow(1.7, 10, 25.9)).toEqual({ from: 1, to: 10, pageCount: 3 })
  })
})

describe('lastPageBefore', () => {
  it('goes straight to the last page with rows', () => {
    expect(lastPageBefore(300, 20, 41)).toBe(3)
    expect(lastPageBefore(4, 20, 41)).toBe(3)
  })

  it('goes to page 1 without rows', () => {
    expect(lastPageBefore(300, 20, 0)).toBe(1)
  })

  it('always goes back, also when the total no longer matches', () => {
    expect(lastPageBefore(3, 20, 200)).toBe(2)
  })
})
