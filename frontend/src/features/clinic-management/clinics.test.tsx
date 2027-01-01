import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { hasText } from '../../i18n/i18n.ts'
import { ApiProblem } from '../medical-requests/services/http.ts'
import { addProblem, checkNewClinic, newClinicInput, timeZones } from './addClinic.ts'
import { ClinicFilterBar } from './ClinicFilterBar.tsx'
import { ClinicPanelSections } from './ClinicPanel.tsx'
import { applyPreset, clearFilters, filtersOf, hasFilters, readClinicQuery as read, writeClinicQuery as write } from './clinicQuery.ts'
import { ClinicTable } from './ClinicTable.tsx'
import { hoursText, weekdayOf } from './clinicText.ts'
import { ClinicTiles } from './ClinicTiles.tsx'
import { mockClinicServices, sampleClinics, sampleDetail, sampleOptions, sampleTiles } from './services/clinicMocks.ts'
import { CLINIC_ATTENTION, CLINIC_PRESETS, CLINIC_STATUSES, WEEKDAYS } from './types.ts'
import { addPeriod, closedWeek, hoursOf, removePeriod, setPeriod, toggleDay } from './weekForm.ts'
import { WeekHoursField } from './WeekHoursField.tsx'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const nothing = () => undefined
/** The words on the screen, without the markup. */
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')

describe('the directory’s address', () => {
  it('keeps every filter, the order, the page and the open clinic', () => {
    const search = 'q=harbor&city=Cebu&service=2&accreditation=DOH&status=active&attention=no-hours&preset=booked&sort=-booked&page=3&clinic=5'
    expect(write(read(`?${search}`))).toBe(search)
    expect(write(read(''))).toBe('')
  })

  it('drops what it doesn’t know', () => {
    expect(write(read('?service=-1&status=open&attention=x&preset=x&sort=price&page=0&clinic=a'))).toBe('')
  })

  it('counts a filter once it narrows the list, and a search from the first letter', () => {
    expect(hasFilters(read('?sort=city&page=2&clinic=5'))).toBe(false)
    expect(hasFilters(read('?q=h'))).toBe(true)
    expect(filtersOf(read('?q=h')).q).toBeUndefined()
    expect(write(clearFilters(read('?q=h&city=Cebu&sort=city&page=2')))).toBe('sort=city')
  })
})

describe('the tiles', () => {
  const tiles = (search = '') =>
    renderToStaticMarkup(<ClinicTiles summary={{ value: sampleTiles, busy: false, error: null, retry: nothing }} query={read(search)} onApply={nothing} />)

  it('equal the rows they open, whatever was filtered before', async () => {
    const rows = { active: sampleTiles.active, booked: sampleTiles.bookedClinics, 'needs-attention': sampleTiles.needsAttention, 'contract-expiring': sampleTiles.contractsExpiring }
    for (const preset of CLINIC_PRESETS) {
      const query = applyPreset(read('?q=x&city=Cebu'), preset)
      const { total } = await mockClinicServices().list({ ...filtersOf(query), sort: 'name', page: 1, pageSize: 10 })
      expect([preset, total]).toEqual([preset, rows[preset]])
    }
  })

  it('show the figures, and mark the one applied until it is chosen again', () => {
    expect(words(tiles())).toContain('1 Active Clinics of 3 clinics 3 Booked in 30 Days appointments at 1 clinic 1.3% of capacity 2 Needs Attention')
    expect(tiles()).not.toContain('aria-pressed="true"')
    expect(tiles('?preset=booked').match(/aria-pressed="true"/g)).toHaveLength(1)
    expect(applyPreset(read('?preset=booked'), 'booked').preset).toBe('')
  })
})

it('the list says what each clinic offers, how full it is and what is wrong', () => {
  const said = words(
    renderToStaticMarkup(
      <ClinicTable list={{ items: [...sampleClinics], total: 3, page: 1, pageSize: 10 }} busy={false} sort="name" onSort={nothing} onPage={nothing} openId={null} onOpen={nothing} empty="None" />,
    ),
  )
  expect(said).toContain('Harbor Sample Clinic Cebu PEME, Dental DOH accredited Jan 4, 2027 3 1.3% Active Appointments affected and 2 more')
  expect(said).toContain('North Sample Clinic Manila PEME — Not offered 0 Not accredited No contract')
})

it('the filters offer only the attention this user can get, and keep a choice they don’t know', () => {
  const bar = (search: string) => words(renderToStaticMarkup(<ClinicFilterBar query={read(search)} options={sampleOptions} optionsError={false} onChange={nothing} onReset={nothing} />))
  expect(bar('')).not.toContain('Prices missing')
  expect(bar('?attention=no-prices&preset=active')).toMatch(/Prices missing.*Showing: Active Clinics/)
  // One that no clinic offers can be added, but has nothing to filter.
  expect(bar('')).not.toContain('Vaccination')
})

describe('the side panel', () => {
  const panel = (change: Partial<typeof sampleDetail> = {}) => words(renderToStaticMarkup(<ClinicPanelSections detail={{ ...sampleDetail, ...change }} />))

  it('says what needs attention, with the number or date', () => {
    expect(panel()).toContain('Appointments affected 2 appointments no longer fit Accreditation expiring DOH accredited, valid until Feb 10, 2027 Contract expiring Until Feb 15, 2027')
    expect(panel({ clinic: sampleClinics[2] })).toContain('Nothing needs attention.')
  })

  it('has the active contacts, today’s hours and the next closures', () => {
    expect(panel()).toContain('Ana Sample Coordinator ana@harbor.test')
    expect(panel()).not.toContain('Gone Sample')
    expect(panel()).toContain('Open today 08:00 AM – 12:00 PM, 01:00 PM – 05:00 PM')
    expect(panel()).toMatch(/Jan 2, 2027 Stocktaking.*Jan 6, 2027 and 2 more days/)
  })

  it('is closed today on a closure, whatever the weekday’s hours', () => {
    expect(panel({ closures: [{ id: 1, date: '2027-01-01', reason: null }] })).toContain('Open today Closed')
  })
})

describe('the week’s hours', () => {
  it('read by weekday', () => {
    expect(weekdayOf('2027-01-03')).toBe('sunday')
    expect(weekdayOf('2027-01-04')).toBe('monday')
    expect(hoursText(sampleDetail.hours, 'sunday')).toBe('Closed')
  })

  it('copy the open day before a newly opened one, without sharing it', () => {
    let week = toggleDay(closedWeek(), 'monday')
    week = setPeriod(addPeriod(week, 'monday'), 'monday', 1, { opensAt: '18:00', closesAt: '20:00' })
    week = toggleDay(week, 'wednesday')
    expect(hoursOf(week)).toEqual([
      { day: 'monday', opensAt: '08:00', closesAt: '17:00' },
      { day: 'monday', opensAt: '18:00', closesAt: '20:00' },
      { day: 'wednesday', opensAt: '08:00', closesAt: '17:00' },
      { day: 'wednesday', opensAt: '18:00', closesAt: '20:00' },
    ])
    week = removePeriod(setPeriod(week, 'wednesday', 0, { opensAt: '09:00' }), 'wednesday', 1)
    expect(week.wednesday).toEqual([{ opensAt: '09:00', closesAt: '17:00' }])
    expect(week.monday[0].opensAt).toBe('08:00')
    expect(toggleDay(week, 'monday').monday).toEqual([])
  })

  it('name every field for a screen reader', () => {
    const html = renderToStaticMarkup(<WeekHoursField week={toggleDay(closedWeek(), 'monday')} onChange={nothing} error="Wrong" />)
    expect(html).toContain('aria-label="Monday, period 1, opens at"')
    expect(words(html)).toContain('Sunday Closed')
    expect(words(html)).toContain('Wrong')
  })
})

describe('adding a clinic', () => {
  const form = { name: ' Harbor ', city: 'Cebu', timeZoneId: 'Asia/Manila', serviceTypeIds: [1], week: toggleDay(closedWeek(), 'friday') }

  it('sends what was entered', () => {
    expect(checkNewClinic(form)).toEqual({})
    expect(newClinicInput(form)).toEqual({ name: 'Harbor', city: 'Cebu', timeZoneId: 'Asia/Manila', serviceTypeIds: [1], hours: [{ day: 'friday', opensAt: '08:00', closesAt: '17:00' }] })
    expect(timeZones()).toContain('Asia/Manila')
  })

  it('asks for what is missing', () => {
    expect(Object.keys(checkNewClinic({ ...form, name: ' ', city: '', week: addPeriod(form.week, 'friday') }))).toEqual(['name', 'city', 'hours'])
  })

  it('keeps the key only when no answer came', () => {
    expect(addProblem(new TypeError('offline'))).toMatchObject({ keepKey: true, unsure: false })
    expect(addProblem(new ApiProblem('unavailable', 503, 'Down'))).toMatchObject({ keepKey: true, text: 'Down' })
    expect(addProblem(new ApiProblem('conflict', 409, 'In use', { code: 'name-taken' }))).toEqual({ fields: { name: 'In use' }, text: null, keepKey: false, unsure: false })
    expect(addProblem(new ApiProblem('conflict', 409, 'Used', { code: 'idempotency-key-reused' }))).toMatchObject({ keepKey: false, unsure: true })
    expect(addProblem(new ApiProblem('validation', 400, 'Wrong', { fieldErrors: { hours: ['A', 'B'] } }))).toMatchObject({ fields: { hours: 'A B' }, text: null })
    expect(addProblem(new ApiProblem('validation', 400, 'Wrong', { fieldErrors: { other: ['A'] } })).text).toBe('Wrong')
  })
})

it('every code has a text', () => {
  const keys = [
    ...CLINIC_STATUSES.map((code) => `status.${code}`),
    ...CLINIC_ATTENTION.map((code) => `attention.${code}`),
    ...CLINIC_PRESETS.map((code) => `tiles.${code}`),
    ...WEEKDAYS.map((code) => `day.${code}`),
  ]
  expect(keys.filter((key) => !hasText(`clinics.${key}`))).toEqual([])
})
