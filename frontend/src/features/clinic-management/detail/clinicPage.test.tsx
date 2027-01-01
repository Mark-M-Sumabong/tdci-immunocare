import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { hasText } from '../../../i18n/i18n.ts'
import { ApiProblem } from '../../medical-requests/services/http.ts'
import { changeProblem } from '../changeProblem.ts'
import { mockClinicServices, sampleAppointments, sampleCalendar, sampleClinics, sampleContracts, sampleDetail, sampleImpact, samplePrices } from '../services/clinicMocks.ts'
import { APPOINTMENT_PROBLEMS, APPOINTMENT_STAGES, CLINIC_STATUSES, CONTRACT_STATUSES, DAY_STATUSES, PERIOD_STATUSES, PRICE_KINDS } from '../types.ts'
import { hoursOf, weekOf } from '../weekForm.ts'
import { AppointmentList } from './AppointmentsTab.tsx'
import {
  accreditationForms,
  accreditationsInput,
  contactForm,
  contactInput,
  detailsForm,
  detailsInput,
  missingAccreditations,
  missingDetails,
  missingWeek,
  newAccreditation,
  switchesFor,
  weekInput,
} from './changeForms.ts'
import { ContractList } from './ContractsTab.tsx'
import { DayDetails } from './DayDetails.tsx'
import { dayState } from './dayText.ts'
import { ImpactNotice } from './ImpactNotice.tsx'
import { OverviewTab } from './OverviewTab.tsx'
import { canEnd, contractInput, missingContract, missingPrice, nextContract, priceInput, priceState, priceText } from './priceForms.ts'
import { PriceList } from './PricesTab.tsx'
import { ScheduleTab } from './ScheduleTab.tsx'
import { needsALook } from './useClinicChange.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const nothing = () => undefined
/** The words on the screen, without the markup. */
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')
const tab = (canManage: boolean) => ({ detail: sampleDetail, canManage, busy: false, service: mockClinicServices(), onSaved: nothing, onOutdated: nothing })

describe('the overview', () => {
  const html = (canManage: boolean) => renderToStaticMarkup(<OverviewTab {...tab(canManage)} />)

  it('shows the clinic, with the contacts who left marked', () => {
    const said = words(html(false))
    expect(said).toContain('1 Pier Road')
    expect(said).toContain('DOH accredited DOH · D-1 Valid until Feb 10, 2027 Expiring')
    expect(said).toMatch(/Ana Sample Coordinator.*Gone Sample Inactive/)
    expect(said).toContain('Show 2 appointments that no longer fit')
  })

  it('offers editing only to those who may', () => {
    expect(html(false)).not.toContain('<button')
    expect(html(true)).toContain('aria-label="Edit Ana Sample"')
    expect(html(true).match(/<button/g)).toHaveLength(7)
  })

  it('says who changed the status, when and why', () => {
    const statusChanges = [{ at: '2027-01-01T01:00:00Z', by: 'Mara Sample', from: 'not-accredited', to: 'active', reason: 'Papers checked' }]
    const said = words(renderToStaticMarkup(<OverviewTab {...tab(false)} detail={{ ...sampleDetail, statusChanges }} />))
    expect(said).toMatch(/Not accredited → Active Papers checked .*2027.* · Mara Sample/)
  })
})

describe('the schedule', () => {
  it('lists the week and the closures to come', () => {
    const said = words(renderToStaticMarkup(<ScheduleTab {...tab(true)} />))
    expect(said).toContain('Sunday Closed Slot length 30 minutes Places per slot 4')
    expect(said).toContain('Jan 2, 2027 Stocktaking Open Again')
    expect(words(renderToStaticMarkup(<ScheduleTab {...tab(false)} />))).not.toMatch(/Open Again|Add Closure|Edit/)
  })

  it('says in words what a day’s colour means', () => {
    const [open, closure, sunday] = sampleCalendar.days
    expect(dayState(open)).toEqual({ tone: 'available', description: 'Places left, 1 of 64 places booked' })
    expect(dayState(closure)).toEqual({ tone: 'limited', description: 'Closed, 2 appointments booked, 2 don’t fit' })
    expect(dayState(sunday)).toEqual({ tone: 'unavailable', description: 'Closed' })
    expect(dayState(undefined)).toEqual({})
  })

  it('shows the slots of the chosen day, or why it is closed', () => {
    const day = (index: number) => words(renderToStaticMarkup(<DayDetails day={sampleCalendar.days[index]} capacityPerSlot={4} />))
    expect(day(0)).toContain('Friday, January 1, 2027 Places left · 1 of 64 places booked')
    expect(day(0)).toContain('08:00 AM 1 / 4 Places left')
    expect(day(1)).toContain('Closed: Stocktaking · 2 appointments booked 2 appointments no longer fit')
  })
})

describe('the appointments', () => {
  const list = (change: Partial<typeof sampleAppointments> = {}) =>
    words(renderToStaticMarkup(<AppointmentList list={{ ...sampleAppointments, ...change }} affected={false} busy={false} onPage={nothing} />))

  it('say what doesn’t fit, and only count those of other people’s requests', () => {
    expect(list()).toContain('MR-31 Sample, Crew E-9 Jan 2, 2027, 08:00 AM Scheduled Clinic is closed')
    expect(list()).toContain('MR-32 Sample, Crew E-9 Jan 4, 2027, 09:30 AM Approved Yes 3 more are on requests you can’t open.')
    expect(list()).toContain('Page 1')
  })

  it('don’t say there are none when there are hidden ones', () => {
    expect(list({ items: [], total: 0 })).toContain('None on a request you can open. 3 more are')
    expect(list({ items: [], total: 0, hidden: 0 })).toContain('No upcoming appointments.')
  })
})

describe('what a change affects', () => {
  const notice = (change: Partial<typeof sampleImpact> = {}) => words(renderToStaticMarkup(<ImpactNotice impact={{ ...sampleImpact, ...change }} agreed={false} onAgree={nothing} />))

  it('lists the appointments the user may see, and counts all of them', () => {
    expect(notice()).toContain('3 booked appointments are affected')
    expect(notice()).toContain('MR-31 · Sample, Crew Jan 2, 2027, 08:00 AM · Clinic is closed and 2 more that aren’t listed here.')
    expect(notice()).toContain('1 time slot already holds more')
    expect(notice()).toContain('I understand that this affects 3 appointments.')
    expect(notice({ items: [] })).toContain('You don’t have access to their 3 requests.')
  })

  it('needs no tick for overbooked slots alone', () => {
    expect(notice({ affected: 0, items: [] })).not.toContain('I understand')
    expect(needsALook({ ...sampleImpact, affected: 0 })).toBe(true)
    expect(needsALook({ ...sampleImpact, affected: 0, overbookedSlots: 0 })).toBe(false)
  })
})

describe('the forms', () => {
  it('send the clinic back unchanged when nothing was edited', () => {
    expect(detailsInput(detailsForm(sampleDetail))).toEqual({
      name: 'Harbor Sample Clinic',
      city: 'Cebu',
      address: '1 Pier Road',
      phone: '+63 32 000 0001',
      email: 'desk@harbor.test',
      timeZoneId: 'Asia/Manila',
    })
    expect(hoursOf(weekOf(sampleDetail.hours))).toEqual(sampleDetail.hours)
    expect(accreditationsInput(accreditationForms(sampleClinics[0].accreditations))).toEqual([{ code: 'DOH', name: 'DOH accredited', number: 'D-1', expiresOn: '2027-02-10' }])
    expect(contactInput(contactForm(sampleDetail.contacts[1]))).toEqual({ name: 'Gone Sample', title: null, email: null, phone: null, isActive: false })
  })

  it('ask for what is missing', () => {
    expect(Object.keys(missingDetails({ ...detailsForm(sampleDetail), name: ' ', city: '' }))).toEqual(['name', 'city'])
    const rows = accreditationForms(sampleClinics[0].accreditations)
    expect(missingAccreditations(rows)).toEqual({})
    expect(Object.keys(missingAccreditations([...rows, newAccreditation(rows)]))).toEqual(['accreditations'])
    expect(newAccreditation(rows).row).toBe(1)
  })

  it('take only whole numbers for the slots', () => {
    const form = { week: weekOf(sampleDetail.hours), slotLength: ' 30 ', capacity: '4' }
    expect(missingWeek(form)).toEqual({})
    expect(weekInput(form)).toMatchObject({ slotLengthMinutes: 30, capacityPerSlot: 4 })
    expect(Object.keys(missingWeek({ ...form, slotLength: '1.5', capacity: '' }))).toEqual(['slotLengthMinutes', 'capacityPerSlot'])
  })

  it('keep the accreditation of a clinic that is switched off', () => {
    expect(switchesFor('inactive', 'active')).toEqual({ active: false, accredited: true })
    expect(switchesFor('inactive', 'not-accredited')).toEqual({ active: false, accredited: false })
    expect(switchesFor('not-accredited', 'active')).toEqual({ active: true, accredited: false })
    expect(switchesFor('active', 'inactive')).toEqual({ active: true, accredited: true })
  })
})

describe('the prices', () => {
  const [item] = samplePrices.items
  const [next, now, old] = item.versions

  it('show the price now, the next one and the earlier ones', () => {
    const said = words(renderToStaticMarkup(<PriceList prices={samplePrices} busy={false} />))
    expect(said).toContain('has no price for them today Dental check')
    expect(said).toContain('PEME bundle PEME-STD Standard PEME Bundle: Chest X-ray, Blood test ₱1,250.50 Jun 1, 2026 to Jan 31, 2027 1 earlier price ₱1,100.00')
    expect(said).toContain('₱1,400.00 From Feb 1, 2027 Current')
    expect(said).not.toMatch(/Withdraw|Change Price/)
  })

  it('offer what the server would accept', () => {
    expect(priceState(item)).toMatchObject({ current: now, upcoming: next, earlier: [old], actions: ['withdraw'] })
    expect(priceState({ ...item, versions: [now, old] }).actions).toEqual(['change', 'end'])
    expect(priceState({ ...item, versions: [old] }).actions).toEqual(['again'])
    expect(renderToStaticMarkup(<PriceList prices={samplePrices} busy={false} onAction={nothing} />)).toContain('aria-label="Withdraw Next Price: PEME bundle"')
  })

  it('send an amount as digits, and never guess at one', () => {
    expect(priceText(' 1,250.50 ')).toBe('1250.50')
    expect(priceText('1,25')).toBe('1,25')
    expect(priceText('12x')).toBe('12x')
  })

  it('ask for what is missing in a new one', () => {
    const empty = { code: '', name: '', kind: null, packageId: '', inclusionIds: [], price: '', from: '' }
    expect(Object.keys(missingPrice(empty))).toEqual(['packageId', 'kind', 'itemCode', 'itemName', 'price', 'from'])
    const form = { code: ' X ', name: 'X-ray', kind: 'inclusion' as const, packageId: '3', inclusionIds: [21], price: '80', from: '2027-01-01' }
    expect(missingPrice(form)).toEqual({})
    expect(Object.keys(missingPrice({ ...form, inclusionIds: [] }))).toEqual(['inclusionIds'])
    expect(priceInput(form)).toEqual({ itemCode: 'X', itemName: 'X-ray', kind: 'inclusion', packageId: 3, inclusionIds: [21], price: '80', from: '2027-01-01' })
  })
})

describe('the contracts', () => {
  it('say when each applies, and why one ended early', () => {
    const said = words(renderToStaticMarkup(<ContractList contracts={sampleContracts} today="2027-01-01" busy={false} onEnd={nothing} />))
    expect(said).toContain('C-2028 Jul 1, 2027 to Jun 30, 2028 Not started Call Off C-2027 Jul 1, 2026 to Jun 30, 2027 Yearly In force End Early')
    expect(said).toContain('Ended early, last day May 31, 2026: Moved Ended C-X')
    expect(said).toContain('Called off before it began: Typo Called off')
    expect(words(renderToStaticMarkup(<ContractList contracts={sampleContracts} today="2027-01-01" busy={false} />))).not.toMatch(/End Early|Call Off/)
  })

  it('can end early only before their last day', () => {
    expect(sampleContracts.map((contract) => canEnd(contract, '2027-01-01'))).toEqual([true, true, false, false])
    expect(canEnd(sampleContracts[1], '2027-06-30')).toBe(false)
  })

  it('renew without a gap', () => {
    expect(nextContract(sampleContracts, '2027-01-01').startsOn).toBe('2028-07-01')
    expect(nextContract([sampleContracts[2]], '2027-01-01').startsOn).toBe('2027-01-01')
    expect(nextContract([], '2027-01-01').startsOn).toBe('2027-01-01')
    expect(Object.keys(missingContract(nextContract([], '2027-01-01')))).toEqual(['reference', 'endsOn'])
    expect(contractInput({ reference: ' C-1 ', startsOn: '2027-01-01', endsOn: '2027-12-31', notes: ' ' })).toEqual({ reference: 'C-1', startsOn: '2027-01-01', endsOn: '2027-12-31', notes: null })
  })
})

describe('a refused change', () => {
  const conflict = (code: string) => new ApiProblem('conflict', 409, 'No', { code })

  it('is shown at the field it is about', () => {
    expect(changeProblem(conflict('has-appointments'), ['name', 'timeZoneId'])).toEqual({ fields: { timeZoneId: 'No' }, text: null, keepKey: false, code: 'has-appointments' })
    expect(changeProblem(conflict('has-appointments'), ['name'])).toMatchObject({ fields: {}, text: 'No' })
    expect(changeProblem(conflict('stale-version'), ['name'])).toMatchObject({ text: 'No', code: 'stale-version' })
  })

  it('doesn’t lose an error the form has no field for', () => {
    expect(changeProblem(new ApiProblem('validation', 400, 'Wrong', { fieldErrors: { from: ['This day has passed.'] } }), []).text).toBe('This day has passed.')
  })
})

it('every code has a text', () => {
  const keys = [
    ...DAY_STATUSES.map((code) => `calendar.status.${code}`),
    ...APPOINTMENT_PROBLEMS.map((code) => `problem.${code}`),
    ...APPOINTMENT_STAGES.map((code) => `stage.${code}`),
    ...CLINIC_STATUSES.map((code) => `statusChange.means.${code}`),
    ...PERIOD_STATUSES.map((code) => `prices.status.${code}`),
    ...PRICE_KINDS.flatMap((code) => [`prices.kind.${code}`, `prices.kindText.${code}`]),
    ...CONTRACT_STATUSES.map((code) => `contracts.status.${code}`),
  ]
  expect(keys.filter((key) => !hasText(`clinics.${key}`))).toEqual([])
})
