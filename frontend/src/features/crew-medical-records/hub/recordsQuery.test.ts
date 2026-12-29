import { describe, expect, it } from 'vitest'
import { applyFigure, clearFilters, filtersOf, hasFilters, isValidRange, readRecordsQuery, trendDates, writeRecordsQuery } from './recordsQuery.ts'

const TODAY = '2026-12-29'
const read = (search: string) => readRecordsQuery(search, TODAY)

describe('the hub’s address', () => {
  it('keeps every filter, the order, the page, the period and the open preview', () => {
    const search =
      'q=Aquino&status=unfit&vessel=3&certificate=MEDICAL_CERTIFICATE&expiry=30&compliance=compliant&preset=expiring-soon&range=custom&from=2026-01-01&to=2026-01-31&sort=-nextExpiry&page=3&crew=8'
    expect(writeRecordsQuery(read(`?${search}`))).toBe(search)
  })

  it('is empty at the defaults', () => {
    expect(writeRecordsQuery(read(''))).toBe('')
    expect(hasFilters(read('?sort=rank&range=90d&crew=8'))).toBe(false)
  })

  it('drops what it doesn’t know', () => {
    const bad = '?status=x&vessel=-1&certificate=a<b&expiry=45&compliance=x&preset=x&range=x&sort=secret&page=0&crew=x'
    expect(writeRecordsQuery(read(bad))).toBe('')
    expect(read('?range=custom&from=2026-02-01&to=2026-01-01').range).toBe('30d')
  })
})

describe('the trend period', () => {
  it('leaves the last 30 days to the server, which knows the company’s today', () => {
    expect(trendDates(read(''), TODAY)).toBeNull()
    expect(trendDates(read('?range=7d'), TODAY)).toEqual({ from: '2026-12-23', to: TODAY })
    expect(trendDates(read('?range=custom&from=2026-01-01&to=2026-01-31'), TODAY)).toEqual({ from: '2026-01-01', to: '2026-01-31' })
  })

  it('takes at most 366 days up to today', () => {
    expect(isValidRange('2025-12-29', TODAY, TODAY)).toBe(true)
    expect(isValidRange('2025-12-28', TODAY, TODAY)).toBe(false)
    expect(isValidRange('2026-12-29', '2026-12-30', TODAY)).toBe(false)
    expect(isValidRange('2026-02-31', TODAY, TODAY)).toBe(false)
  })
})

describe('the filters', () => {
  it('send nothing for a single letter, or for a filter not chosen', () => {
    expect(Object.values(filtersOf(read('?q=a'))).every((value) => value === undefined)).toBe(true)
    expect(filtersOf(read('?q=an&vessel=3'))).toMatchObject({ q: 'an', vessel: 3 })
  })

  it('are replaced by a tile’s, so the table shows the tile’s own number', () => {
    const query = applyFigure(read('?q=an&status=unfit&vessel=3&page=2&sort=rank&range=90d'), { preset: 'valid-clearances' })
    expect(writeRecordsQuery(query)).toBe('preset=valid-clearances&range=90d&sort=rank')
    expect(writeRecordsQuery(clearFilters(query))).toBe('range=90d&sort=rank')
  })
})
