import { describe, expect, it } from 'vitest'
import { EMPTY_FILTER_QUERY, hasFilters, isDay, readFilterQuery, writeFilterQuery } from './filterQuery.ts'

const categories = ['Request', 'Results']

describe('readFilterQuery', () => {
  it('reads every filter', () => {
    expect(readFilterQuery('?category=Results&from=2026-12-01&to=2026-12-09&q=%20lab%20&page=3', categories)).toEqual({
      category: 'Results',
      from: '2026-12-01',
      to: '2026-12-09',
      search: 'lab',
      page: 3,
    })
  })

  it('drops what a stale or hand-edited link gets wrong', () => {
    expect(readFilterQuery('category=Cost&from=2026-02-31&to=yesterday&page=-2', categories)).toEqual(EMPTY_FILTER_QUERY)
    expect(readFilterQuery('page=1.5', categories).page).toBe(1)
    expect(readFilterQuery('from=2026-12-09&to=2026-12-01', categories)).toMatchObject({ from: '2026-12-09', to: '' })
  })

  it('without the list, takes any category shaped like a name', () => {
    expect(readFilterQuery('category=Cost').category).toBe('Cost')
    expect(readFilterQuery('category=%3Cscript%3E').category).toBe('')
    expect(readFilterQuery('category=1').category).toBe('')
  })
})

describe('writeFilterQuery', () => {
  it('writes only what is set, and keeps other parameters', () => {
    expect(writeFilterQuery({ category: 'Request', from: '', to: '2026-12-09', search: ' x ', page: 2 }, 'tab=audit&q=old&page=9')).toBe(
      'tab=audit&category=Request&to=2026-12-09&q=x&page=2',
    )
    expect(writeFilterQuery(EMPTY_FILTER_QUERY, 'category=Results&page=2')).toBe('')
  })

  it('round-trips', () => {
    const filters = { category: 'Results', from: '2026-12-01', to: '2026-12-02', search: 'a&b=c', page: 4 }
    expect(readFilterQuery(writeFilterQuery(filters, ''), categories)).toEqual(filters)
  })
})

describe('helpers', () => {
  it('knows a real day', () => {
    expect(isDay('2028-02-29')).toBe(true)
    expect(isDay('2026-02-29')).toBe(false)
    expect(isDay('2026-1-01')).toBe(false)
  })

  it('counts filters but not the page', () => {
    expect(hasFilters({ ...EMPTY_FILTER_QUERY, page: 3 })).toBe(false)
    expect(hasFilters({ ...EMPTY_FILTER_QUERY, search: ' ' })).toBe(false)
    expect(hasFilters({ ...EMPTY_FILTER_QUERY, to: '2026-12-01' })).toBe(true)
  })
})
