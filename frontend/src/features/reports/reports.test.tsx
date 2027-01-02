import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { ApiProblem } from '../medical-requests/services/http.ts'
import { ClinicsReport } from './ClinicsReport.tsx'
import { CostReport } from './CostReport.tsx'
import { PerformanceReport } from './PerformanceReport.tsx'
import { ReadinessReport } from './ReadinessReport.tsx'
import { ReportFilterBar } from './ReportFilterBar.tsx'
import { countTicks, endMonths, monthsBetween, monthsOf, readReportQuery as read, sortClinics, startingIn, writeReportQuery as write } from './reportQuery.ts'
import { ReportSection } from './ReportSection.tsx'
import { countTrend, daysTrend, monthsText, percentTrend } from './reportText.ts'
import { ReportTiles } from './ReportTiles.tsx'
import { withReason } from './services/index.ts'
import type { ReportClinics, ReportCost, ReportOptions, ReportPerformance, ReportReadiness, ReportVolume } from './types.ts'
import { VolumeReport } from './VolumeReport.tsx'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const nothing = () => undefined
/** The words on the screen, without the markup. */
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&amp;/g, '&').replace(/\s+/g, ' ')
const counts = (submitted: number, completed: number, rejected = 0, cancelled = 0) => ({ submitted, completed, rejected, cancelled })

const options: ReportOptions = {
  sections: ['volume', 'readiness'],
  purposes: [{ id: 1, name: 'PEME' }, { id: 2, name: 'Renewal' }],
  clinics: [{ id: 7, name: 'Harbor Sample Clinic' }],
  thisMonth: '2027-01',
  earliestMonth: '2022-01',
  maxMonths: 24,
}

const volume: ReportVolume = {
  period: { from: '2026-11', to: '2026-12', previousFrom: '2026-09', previousTo: '2026-10' },
  totals: counts(1200, 30, 2, 1),
  previous: counts(1188, 32, 0, 0),
  openNow: 14,
  months: [
    { month: '2026-11', soFar: false, inPeriod: true, counts: counts(700, 10, 2, 0) },
    { month: '2026-12', soFar: false, inPeriod: true, counts: counts(500, 20, 0, 1) },
    { month: '2027-01', soFar: true, inPeriod: false, counts: counts(3, 4) },
  ],
  purposes: [
    { purposeId: 1, name: 'PEME', counts: counts(300, 20, 2, 1) },
    { purposeId: 2, name: 'Renewal', counts: counts(900, 10) },
  ],
}

const readiness: ReportReadiness = {
  period: volume.period,
  readyPercent: 62.5,
  previousReadyPercent: 60,
  targetPercent: 95,
  months: [
    { month: '2026-11', soFar: false, inPeriod: true, readyPercent: null },
    { month: '2026-12', soFar: false, inPeriod: true, readyPercent: 62.5 },
    { month: '2027-01', soFar: true, inPeriod: false, readyPercent: 64 },
  ],
}

const onTime = (met: number, breached: number, onTimePercent?: number) => ({ met, breached, onTimePercent })
const step = (name: string, requests: number, medianDays?: number, targetDays?: number, onTimePercent?: number, slowest = false) => ({
  step: name,
  name,
  requests,
  medianDays,
  targetDays,
  onTimePercent,
  slowest,
})
// A figure from too few requests is left out of the answer, which the generated types call null.
const performance = {
  period: volume.period,
  onTime: onTime(12, 4, 75),
  previousOnTimePercent: 74,
  turnaroundDays: 4.3,
  previousTurnaroundDays: 5.5,
  minimumRequests: 5,
  months: [
    { month: '2026-11', soFar: false, inPeriod: true, onTime: onTime(2, 1) },
    { month: '2026-12', soFar: false, inPeriod: true, onTime: onTime(10, 3, 77) },
    { month: '2027-01', soFar: true, inPeriod: false, onTime: onTime(0, 0) },
  ],
  steps: [step('Approval', 16, 2.5, 1, 40, true), step('Examination', 2)],
} as unknown as ReportPerformance

const clinic = (clinicId: number, name: string, completed: number, percent?: number, clinicDays?: number, turnaroundDays?: number) => ({
  clinicId,
  name,
  completed,
  onTime: onTime(completed, 0, percent),
  clinicDays,
  turnaroundDays,
})
const clinics = {
  period: volume.period,
  minimumRequests: 5,
  clinics: [clinic(1, 'Most', 9, 60, 2, 8), clinic(2, 'Best', 6, 90, undefined, 4), clinic(3, 'Few', 2)],
} as unknown as ReportClinics

const amounts = (requests: number, total: string, medianTotal?: string) => ({ requests, total, company: total, crew: '0.00', medianTotal })
const pesos = {
  currency: 'PHP',
  totals: amounts(9, '9007199254740993.01', '1000.50'),
  previous: amounts(2, '20.00'),
  months: [
    { month: '2026-12', soFar: false, inPeriod: true, amounts: amounts(9, '9007199254740993.01', '1000.50') },
    { month: '2027-01', soFar: true, inPeriod: false, amounts: amounts(0, '0.00') },
  ],
  purposes: [{ id: 1, name: 'PEME', amounts: amounts(3, '3000.00') }],
  clinics: [{ id: 7, name: 'Harbor Sample Clinic', amounts: amounts(3, '3000.00') }],
}
const cost = { period: volume.period, completed: 12, leftOut: 3, minimumRequests: 5, currencies: [pesos] } as unknown as ReportCost

describe('the address', () => {
  it('keeps the filters, and leaves out the defaults', () => {
    for (const search of ['', 'period=last-12&purpose=1&clinic=7', 'from=2026-02&to=2026-05', 'period=this-month']) {
      expect(write(read(`?${search}`))).toBe(search)
    }
  })

  it('falls back when it makes no sense', () => {
    for (const search of ['period=custom', 'period=last-5', 'from=2026-05&to=2026-02', 'from=2026-13&to=2026-14', 'from=2026-05', 'purpose=0&clinic=x']) {
      expect(write(read(`?${search}`))).toBe('')
    }
  })
})

describe('the months', () => {
  it('are counted back from the company’s month, over a new year', () => {
    expect(monthsOf(read(''), '2027-01')).toEqual({ from: '2026-07', to: '2026-12' })
    expect(monthsOf(read('?period=last-3'), '2027-01')).toEqual({ from: '2026-10', to: '2026-12' })
    expect(monthsOf(read('?period=last-12'), '2027-01')).toEqual({ from: '2026-01', to: '2026-12' })
    expect(monthsOf(read('?period=this-month'), '2027-01')).toEqual({ from: '2027-01', to: '2027-01' })
    expect(monthsOf(read('?from=2026-02&to=2026-05'), '2027-01')).toEqual({ from: '2026-02', to: '2026-05' })
  })

  it('offered can’t make a period the server refuses', () => {
    expect(startingIn('2026-08', '2026-05', options)).toEqual({ from: '2026-08', to: '2026-08' })
    expect(startingIn('2024-01', '2026-12', options)).toEqual({ from: '2024-01', to: '2025-12' })
    expect(startingIn('2026-08', '2026-12', options)).toEqual({ from: '2026-08', to: '2026-12' })
    for (const from of monthsBetween(options.earliestMonth, options.thisMonth)) {
      const ends = endMonths(from, options)
      expect(ends.at(-1)).toBe(from)
      expect(ends.length).toBeLessThanOrEqual(24)
      expect(ends[0] <= options.thisMonth).toBe(true)
    }
    expect(endMonths('2024-01', options)).toHaveLength(24)
    expect(endMonths('2026-12', options)).toEqual(['2027-01', '2026-12'])
  })
})

it('an axis of counts has whole, round steps that reach the largest', () => {
  expect(countTicks(0)).toEqual([0, 1])
  expect(countTicks(3)).toEqual([0, 1, 2, 3])
  expect(countTicks(7)).toEqual([0, 2, 4, 6, 8])
  for (let largest = 1; largest < 30_000; largest = Math.ceil(largest * 1.07)) {
    const ticks = countTicks(largest)
    expect(ticks.at(-1)).toBeGreaterThanOrEqual(largest)
    expect(ticks.length).toBeLessThanOrEqual(5)
    expect(ticks.every(Number.isInteger)).toBe(true)
  }
})

it('a change says how much, which way and against what', () => {
  expect(countTrend(1200, 1188, 'x')).toEqual({ direction: 'up', spoken: 'Up', text: '12 more than x' })
  expect(countTrend(3, 1500, 'x').text).toBe('1,497 fewer than x')
  expect(countTrend(3, 3, 'x')).toEqual({ direction: 'flat', spoken: 'No change', text: 'Same as x' })
  expect(percentTrend(62.5, 60, 'x').text).toBe('2.5 points higher than x')
  expect(percentTrend(60.04, 60, 'x').direction).toBe('flat')
  expect(percentTrend(75, 74, 'x', true).text).toBe('1 point higher than x')
  expect(percentTrend(70, 74, 'x', true).text).toBe('4 points lower than x')
  expect(daysTrend(4.3, 5.5, 'x')).toEqual({ direction: 'down', spoken: 'Down', text: '1.2 days shorter than x' })
  expect(monthsText({ from: '2026-12', to: '2026-12' })).toBe('Dec 2026')
})

describe('the filters', () => {
  const bar = (search: string, choices = options) =>
    renderToStaticMarkup(<ReportFilterBar query={read(search)} options={choices} onChange={nothing} onReset={nothing} />)

  it('offer clinics only to those who may compare them', () => {
    expect(bar('')).toContain('Harbor Sample Clinic')
    // The API leaves the field out.
    const withoutClinics = { ...options, clinics: undefined } as unknown as ReportOptions
    expect(words(bar('', withoutClinics))).not.toContain('Clinic')
  })

  it('ask for months only when they are chosen, and keep what the address says', () => {
    expect(words(bar(''))).not.toContain('First month')
    expect(bar('?from=2026-02&to=2026-05')).toContain('<option value="2026-02" selected="">Feb 2026</option>')
    expect(bar('?from=2015-02&to=2015-05')).toContain('<option value="2015-02" selected="">Feb 2015</option>')
    expect(bar('?purpose=99')).toContain('Unknown (99)')
  })
})

describe('the tiles', () => {
  it('show the totals and their change', () => {
    const said = words(renderToStaticMarkup(<ReportTiles volume={volume} readiness={readiness} busy={false} />))
    expect(said).toContain('1,200 Submitted Up 12 more than Sep 2026 – Oct 2026')
    expect(said).toContain('30 Completed Down 2 fewer than Sep 2026 – Oct 2026')
    expect(said).toContain('14 Open Now As of today, whatever the period')
    expect(said).toContain('62.5% Ready Crew Up 2.5 points higher than Oct 2026 In Dec 2026, target 95.0%')
  })

  it('for performance and cost are there only for those who may see them', () => {
    const tiles = (props: object) => words(renderToStaticMarkup(<ReportTiles volume={volume} readiness={readiness} busy={false} {...props} />))
    expect(tiles({})).not.toMatch(/On Time|Turnaround|Cost/)
    const said = tiles({ performance, cost })
    expect(said).toContain('75% On Time Up 1 point higher than Sep 2026 – Oct 2026 12 of 16 requests within the SLA')
    expect(said).toContain('4.3 days Turnaround Down 1.2 days shorter than Sep 2026 – Oct 2026 Median, in working days')
    // The server's digits, which a floating point number couldn't hold.
    expect(said).toContain('₱9,007,199,254,740,993.01 Estimated Cost ₱20.00 in Sep 2026 – Oct 2026 For 9 completed requests')
    expect(tiles({ performance: { ...performance, onTime: onTime(2, 1), turnaroundDays: undefined } })).toContain('— On Time Not enough data — Turnaround Not enough data')
    expect(tiles({ cost: { ...cost, currencies: [{ ...pesos, previous: amounts(0, '0.00') }] } })).not.toContain('₱0.00')
    expect(tiles({ cost: { ...cost, currencies: [] } })).toContain('— Estimated Cost No complete estimates in these months')
  })

  it('never add currencies together', () => {
    const dollars = { ...pesos, currency: 'USD', totals: amounts(1, '10.00') }
    const html = renderToStaticMarkup(<ReportTiles volume={volume} readiness={readiness} cost={{ ...cost, currencies: [dollars, pesos] } as unknown as ReportCost} busy={false} />)
    expect(words(html)).toContain('₱9,007,199,254,740,993.01 Estimated Cost and $10.00')
  })

  it('have no change when the answer has none, and no figure while there is none', () => {
    const current = { ...volume, previous: undefined, period: { from: '2027-01', to: '2027-01' } } as unknown as ReportVolume
    expect(words(renderToStaticMarkup(<ReportTiles volume={current} readiness={null} busy={false} />))).not.toContain('than')
    expect(words(renderToStaticMarkup(<ReportTiles volume={null} readiness={null} busy />)).match(/—/g)).toHaveLength(4)
  })
})

describe('the sections', () => {
  it('volume: the running month is on the chart and not in the totals', () => {
    const html = renderToStaticMarkup(<VolumeReport volume={volume} />)
    expect(html).toContain('aria-label="Jan 2027 so far: Submitted 3, Completed 4"')
    expect(html.match(/period-chart__line--unfinished/g)).toHaveLength(2)
    const said = words(html)
    expect(said).toContain('Nov 2026 700 10 2 0 Dec 2026 500 20 0 1 Jan 2027 so far (not in the totals) 3 4 0 0 Total 1,200 30 2 1')
    expect(said).toContain('Renewal 900 75.0%')
  })

  it('volume says so when there is nothing', () => {
    const empty = { ...volume, months: volume.months.map((month) => ({ ...month, counts: counts(0, 0) })), purposes: [] }
    const html = renderToStaticMarkup(<VolumeReport volume={empty} />)
    expect(html).toContain('No requests were submitted or ended in these months.')
    expect(html).not.toContain('<svg')
  })

  it('readiness: a month without a figure is a gap, never 0%', () => {
    const html = renderToStaticMarkup(<ReadinessReport readiness={readiness} filtered={false} />)
    expect(html).toContain('aria-label="Nov 2026: Ready crew No figure"')
    expect(words(html)).toContain('Nov 2026 No figure Dec 2026 62.5% Jan 2027 so far 64.0%')
    expect(words(html)).toContain('Target 95.0%')
    expect(html).not.toContain('don’t change it')
    expect(renderToStaticMarkup(<ReadinessReport readiness={readiness} filtered />)).toContain('don’t change it')
  })

  it('performance: too few requests is said, never 0%, and the slowest step is marked in words', () => {
    const html = renderToStaticMarkup(<PerformanceReport performance={performance} />)
    expect(html).toContain('aria-label="Nov 2026: On time % Not enough data"')
    const said = words(html)
    expect(said).toContain('Nov 2026 2 1 Not enough data Dec 2026 10 3 77%')
    expect(said).toContain('Total 12 4 75%')
    expect(said).toContain('Approval Furthest over its target 16 2.5 days 1.0 days 40% Examination 2 Not enough data Not enough data Not enough data')
    const empty = { ...performance, months: performance.months.map((month) => ({ ...month, onTime: onTime(0, 0) })), steps: [step('Approval', 0)] } as unknown as ReportPerformance
    expect(words(renderToStaticMarkup(<PerformanceReport performance={empty} />))).toContain('No requests with SLA times were completed')
  })

  it('clinics: those with too few requests stay last, however it is sorted', () => {
    const names = (sort: Parameters<typeof sortClinics>[1]) => sortClinics(clinics.clinics, sort, 5).map(({ name }) => name)
    expect(names('completed')).toEqual(['Most', 'Best', 'Few'])
    expect(names('name')).toEqual(['Best', 'Most', 'Few'])
    expect(names('on-time')).toEqual(['Best', 'Most', 'Few'])
    expect(names('turnaround')).toEqual(['Best', 'Most', 'Few'])
    // A clinic without the figure comes after those with one.
    expect(names('clinic-days')).toEqual(['Most', 'Best', 'Few'])
    expect(words(renderToStaticMarkup(<ClinicsReport clinics={clinics} />))).toContain('Few 2 2 0 Not enough data Not enough data Not enough data')
  })

  it('cost: exact amounts, what is left out, and clinics only when the answer has them', () => {
    const html = renderToStaticMarkup(<CostReport cost={cost} />)
    expect(html).toContain('aria-label="Dec 2026: Estimated total ₱9,007,199,254,740,993.01"')
    // Not ₱0: its requests weren't free.
    expect(html).toContain('aria-label="Jan 2027 so far: Estimated total No estimates"')
    const said = words(html)
    expect(said).toContain('3 of 12 completed requests are left out')
    expect(said).toContain('PEME 3 ₱3,000.00 ₱3,000.00 ₱0.00 Not enough data')
    expect(said).toContain('Estimated cost by clinic')
    const withoutClinics = { ...cost, currencies: [{ ...pesos, clinics: undefined }] } as unknown as ReportCost
    expect(words(renderToStaticMarkup(<CostReport cost={withoutClinics} />))).not.toContain('clinic')
    const two = { ...cost, currencies: [pesos, { ...pesos, currency: 'USD' }] } as unknown as ReportCost
    expect(words(renderToStaticMarkup(<CostReport cost={two} />))).toContain('Estimated cost by purpose (USD)')
  })

  it('every table can be exported, by its own name, once its figures are there', () => {
    const buttons = (onExport?: () => void) => renderToStaticMarkup(<VolumeReport volume={volume} onExport={onExport} />).match(/<button[^>]*>/g)
    expect(buttons(nothing)).toHaveLength(2)
    expect(buttons(nothing)?.[1]).toContain('aria-label="Export CSV: Requests by purpose"')
    expect(buttons(nothing)?.join()).not.toContain('disabled')
    expect(buttons()?.every((button) => button.includes('disabled'))).toBe(true)
  })

  it('a refused month is explained with the server’s own words', () => {
    const refused = new ApiProblem('validation', 400, 'One or more validation errors occurred.', { fieldErrors: { from: ['Reports go back 5 years at most.'] } })
    expect(withReason(refused)).toMatchObject({ kind: 'validation', message: 'Reports go back 5 years at most.' })
    const other = new ApiProblem('forbidden', 403, 'No.')
    expect(withReason(other)).toBe(other)
  })

  it('a section that failed says why and can be tried again', () => {
    const html = renderToStaticMarkup(
      <ReportSection id="volume" icon={null} report={{ value: null, busy: false, error: 'No connection.', retry: nothing }} file={async () => ({ blob: new Blob(), fileName: 'x.csv' })}>
        {() => 'figures'}
      </ReportSection>,
    )
    expect(words(html)).toContain('The volume couldn’t be loaded No connection. Try again')
    expect(html).not.toContain('figures')
  })
})
