import { describe, expect, it } from 'vitest'
import { applyFigure, clearFilters, filtersOf, hasFilters, isWeekShown, readWorkforceQuery as read, vesselFigure, weekFigure, writeWorkforceQuery as write } from './workforceQuery.ts'

const TODAY = '2026-12-30'
const WEEK = { from: '2027-01-04', to: '2027-01-10' }

describe('the page’s address', () => {
  it('keeps every filter, the order and the page', () => {
    const search =
      'q=Aquino&vessel=3&joiningVessel=4&position=Chief+Cook&readiness=expired&onJoining=overdue&blocker=no-record&progress=late&joining=custom&from=2027-01-01&to=2027-01-31&preset=needs-attention&sort=-joining&page=3&crew=8'
    expect(write(read(`?${search}`))).toBe(search)
  })

  it('is empty at the defaults', () => {
    expect(write(read(''))).toBe('')
    expect(read('').sort).toBe('attention')
    expect(hasFilters(read('?sort=name&page=2&crew=8'))).toBe(false)
  })

  it('drops what it doesn’t know', () => {
    expect(write(read('?vessel=-1&joiningVessel=x&readiness=unfit&onJoining=x&blocker=x&progress=x&joining=5d&preset=x&sort=-attention&page=0'))).toBe('')
    expect(write(read('?joining=custom&from=2027-02-01&to=2027-01-01'))).toBe('')
    expect(write(read('?joining=custom&from=2027-02-31&to=2027-03-01'))).toBe('')
  })
})

describe('the filters', () => {
  it('send nothing for a single letter, or for a filter not chosen', () => {
    expect(Object.values(filtersOf(read('?q=a'), TODAY)).every((value) => value === undefined)).toBe(true)
  })

  it('count a period from the company’s today, that day included', () => {
    expect(filtersOf(read('?joining=30d'), TODAY)).toMatchObject({ joiningFrom: '2026-12-30', joiningTo: '2027-01-29' })
    expect(filtersOf(read('?joining=custom&from=2027-01-01&to=2027-01-02'), TODAY)).toMatchObject({ joiningFrom: '2027-01-01', joiningTo: '2027-01-02' })
  })

  it('are replaced by a figure’s, so the list shows the figure’s own number', () => {
    const query = applyFigure(read('?q=an&vessel=3&joining=7d&sort=name&page=2'), { preset: 'ready-now' })
    expect(write(query)).toBe('preset=ready-now&sort=name')
    expect(write(clearFilters(query))).toBe('sort=name')
  })

  it('follow a week chosen on the chart', () => {
    const query = applyFigure(read(''), weekFigure(WEEK))
    expect(write(query)).toBe('joining=custom&from=2027-01-04&to=2027-01-10')
    expect(isWeekShown(query, WEEK)).toBe(true)
    expect(isWeekShown(read(''), WEEK)).toBe(false)
  })

  it('show a vessel’s next 30 days, or whoever joins it later when no one does by then', () => {
    const vessel = { vessel: { id: 3, name: 'MV Sample' }, ready: 0, notReady: 0, nextJoining: '2027-03-01' }
    expect(vesselFigure({ ...vessel, joiningSoon: 2 })).toEqual({ joiningVesselId: 3, preset: 'joining-soon' })
    expect(vesselFigure({ ...vessel, joiningSoon: 0 })).toEqual({ joiningVesselId: 3, preset: '' })
  })
})
