import { describe, expect, it } from 'vitest'
import {
  applyChoice,
  applyMonth,
  applyPreset,
  clearFilters,
  filtersOf,
  isMonthShown,
  isNarrowed,
  readCertificateQuery as read,
  writeCertificateQuery as write,
} from './certificateQuery.ts'

const TODAY = '2026-12-30'
const MONTH = { from: '2027-01-01', to: '2027-01-31' }

describe('the page’s address', () => {
  it('keeps every filter, the order and the page', () => {
    const search =
      'q=Aquino&type=VACCINATION&status=expired&renewal=late&required=true&expires=custom&from=2027-01-01&to=2027-01-31&vessel=3&position=Chief+Cook&preset=all&sort=-joining&page=3&crew=8'
    expect(write(read(`?${search}`))).toBe(search)
  })

  it('opens with what to renew, the soonest first, and is empty then', () => {
    expect(read('')).toMatchObject({ preset: 'to-renew', sort: 'expiry' })
    expect(write(read(''))).toBe('')
    expect(isNarrowed(read('?preset=missing&sort=name&page=2&crew=8'))).toBe(false)
  })

  it('drops what it doesn’t know', () => {
    expect(write(read('?type=x&status=unfit&renewal=x&required=1&expires=5d&vessel=-1&preset=x&sort=outcome&page=0&crew=x'))).toBe('')
    expect(write(read('?expires=custom&from=2027-02-01&to=2027-01-01'))).toBe('')
  })
})

describe('the filters', () => {
  it('send the tile, but nothing for everything or a single letter', () => {
    expect(filtersOf(read(''), TODAY).preset).toBe('to-renew')
    expect(Object.values(filtersOf(read('?preset=all&q=a'), TODAY)).every((value) => value === undefined)).toBe(true)
  })

  it('count a period from the company’s today', () => {
    expect(filtersOf(read('?expires=90d'), TODAY)).toMatchObject({ expiresFrom: '2026-12-30', expiresTo: '2027-03-30' })
  })

  it('are replaced by a tile’s or month’s, so the list shows its number', () => {
    const query = read('?q=an&vessel=3&sort=name&page=2')
    expect(write(applyPreset(query, 'missing'))).toBe('preset=missing&sort=name')
    const month = applyMonth(query, MONTH)
    expect(write(month)).toBe('required=true&expires=custom&from=2027-01-01&to=2027-01-31&preset=all&sort=name')
    expect(isMonthShown(month, MONTH)).toBe(true)
    expect(write(clearFilters(month))).toBe('sort=name')
  })

  it('take the tile off only for a question of their own', () => {
    expect(applyChoice(read(''), { status: 'missing' }).preset).toBe('all')
    expect(applyChoice(read(''), { expires: '365d' }).preset).toBe('all')
    expect(applyChoice(read(''), { vesselId: 3 }).preset).toBe('to-renew')
    expect(applyChoice(read('?preset=missing'), { status: '' }).preset).toBe('missing')
  })
})
