import { describe, expect, it } from 'vitest'
import { directionOf, nextSort } from './tableSort.ts'

describe('table sort', () => {
  it('reads a column’s direction', () => {
    expect(directionOf('crew', 'crew')).toBe('ascending')
    expect(directionOf('-crew', 'crew')).toBe('descending')
    expect(directionOf('-crew', 'status')).toBe('none')
  })

  it('sorts ascending first, then the other way round', () => {
    expect(nextSort('-requested', 'crew')).toBe('crew')
    expect(nextSort('crew', 'crew')).toBe('-crew')
    expect(nextSort('-crew', 'crew')).toBe('crew')
  })
})
