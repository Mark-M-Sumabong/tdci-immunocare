import { describe, expect, it, vi } from 'vitest'
import { ApiProblem } from '../../../services/http.ts'
import type { ChangeRequest, RescheduleOptions } from '../types.ts'
import {
  crewMessage,
  hasNewSlot,
  initialForm,
  keepLast,
  payloadOf,
  rescheduleDays,
  sameForm,
  slotLost,
  validateForm,
  type HeldSlot,
  type RescheduleFormState,
} from './rescheduleForm.ts'

vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const held: HeldSlot = { clinicId: 4, appointmentDate: '2027-03-03', appointmentStartTime: '10:00', timeZoneId: 'Asia/Manila' }
const form = (changes: Partial<RescheduleFormState> = {}): RescheduleFormState => ({
  clinicId: null,
  date: '2027-03-04',
  time: '09:00',
  reasonCode: 'crew-unavailable',
  reasonText: '',
  ...changes,
})

const options = (clinicId = 4): RescheduleOptions =>
  ({
    earliestDate: '2027-03-03',
    schedule: {
      current: held,
      clinic: { id: clinicId, name: 'WellCare', city: 'Pasay City', timeZoneId: 'Asia/Manila' },
      days: [
        { date: '2027-03-02', status: 'available', slots: [{ startTime: '09:00', status: 'available' }] },
        { date: '2027-03-03', status: 'full', slots: [{ startTime: '10:00', status: 'full' }] },
        {
          date: '2027-03-04',
          status: 'available',
          slots: [
            { startTime: '09:00', status: 'available' },
            { startTime: '10:00', status: 'full' },
          ],
        },
      ],
    },
  }) as unknown as RescheduleOptions

describe('the form', () => {
  it('starts empty, or from the draft', () => {
    expect(initialForm(null, 4)).toEqual(form({ date: null, time: null, reasonCode: '' }))
    const draft = (payload: unknown) => ({ payload, reasonCode: 'other', reasonText: 'Storm' }) as Pick<ChangeRequest, 'payload' | 'reasonCode' | 'reasonText'>
    expect(initialForm(draft({ clinicId: 9, appointmentDate: '2027-03-04', appointmentStartTime: '09:00' }), 4)).toEqual(
      form({ clinicId: 9, reasonCode: 'other', reasonText: 'Storm' }),
    )
    // The clinic it has now isn't "another clinic", and a time without a date is dropped.
    expect(initialForm(draft({ clinicId: 4, appointmentDate: null, appointmentStartTime: '09:00' }), 4)).toMatchObject({ clinicId: null, date: null, time: null })
  })

  it('sends the clinic it has now when no other was chosen', () => {
    expect(payloadOf(form(), 4)).toEqual({ clinicId: 4, appointmentDate: '2027-03-04', appointmentStartTime: '09:00' })
    expect(payloadOf(form({ clinicId: 9 }), 4).clinicId).toBe(9)
  })

  it('ignores spaces around the remarks when looking for changes', () => {
    expect(sameForm(form({ reasonText: ' a ' }), form({ reasonText: 'a' }))).toBe(true)
    expect(sameForm(form({ time: '09:30' }), form())).toBe(false)
  })

  it('needs a new slot, a reason, and remarks for Other', () => {
    expect(validateForm(form(), held)).toEqual({})
    expect(Object.keys(validateForm(form({ date: null, time: null, reasonCode: '' }), held))).toEqual(['appointmentDate', 'reasonCode'])
    expect(Object.keys(validateForm(form({ time: null }), held))).toEqual(['appointmentStartTime'])
    expect(Object.keys(validateForm(form({ reasonCode: 'other', reasonText: ' ' }), held))).toEqual(['reasonText'])
  })

  it('refuses the current appointment, but not the same time at another clinic', () => {
    const same = form({ date: '2027-03-03', time: '10:00' })
    expect(validateForm(same, held).appointmentStartTime).toMatch(/current appointment/)
    expect(hasNewSlot(same, held)).toBe(false)
    expect(validateForm({ ...same, clinicId: 9 }, held)).toEqual({})
    expect(hasNewSlot({ ...same, clinicId: 9 }, held)).toBe(true)
  })
})

describe('the calendar', () => {
  it('closes days before the notice ends, and marks the current appointment without offering it', () => {
    const days = rescheduleDays(options())
    expect(days[0].state).toMatchObject({ disabled: true, description: 'Too soon to reschedule to' })
    expect(days[1].slots).toEqual([expect.objectContaining({ value: '10:00', disabled: true, status: 'Current' })])
    expect(days[2].state.disabled).toBeFalsy()
  })

  it('does not mark the current appointment at another clinic', () => {
    expect(rescheduleDays(options(9))[1].slots[0].status).toBe('Full')
  })

  it('notices that the chosen time was taken', () => {
    expect(slotLost(form(), options(), 4)).toBe(false)
    expect(slotLost(form({ time: '10:00' }), options(), 4)).toBe(true)
    // Another month or clinic on screen says nothing about it.
    expect(slotLost(form({ date: '2027-04-01' }), options(), 4)).toBe(false)
    expect(slotLost(form({ clinicId: 9, time: '10:00' }), options(), 4)).toBe(false)
  })
})

describe('loading again', () => {
  const offline = () => Promise.reject(new TypeError('Failed to fetch'))

  it('keeps the last value of the same thing when a later load gets no answer', async () => {
    const load = keepLast<string>()
    await expect(load('a', offline)).rejects.toThrow()
    await load('a', () => Promise.resolve('first'))
    await expect(load('a', offline)).resolves.toBe('first')
    await expect(load('b', offline)).rejects.toThrow()
  })

  it('still shows that access was lost', async () => {
    const load = keepLast<string>()
    await load('a', () => Promise.resolve('first'))
    await expect(load('a', () => Promise.reject(new ApiProblem('forbidden', 403, 'No')))).rejects.toThrow()
  })
})

describe('Notify Crew', () => {
  const change = (status: string, clinic: string | null = null) =>
    ({
      status,
      changes: [
        ...(clinic ? [{ field: 'clinicId', before: null, after: { value: '9', label: clinic } }] : []),
        { field: 'appointmentDate', before: null, after: { value: '2027-03-04', label: null } },
        { field: 'appointmentStartTime', before: null, after: { value: '09:00', label: null } },
      ],
    }) as unknown as Pick<ChangeRequest, 'status' | 'changes'>

  it('never announces a date before it is approved', () => {
    for (const present of [null, change('PendingApproval'), change('Rejected')]) {
      expect(crewMessage(present)).toMatch(/current appointment stands/)
    }
  })

  it('gives the new appointment once applied, with the clinic only when it changed', () => {
    expect(crewMessage(change('Applied'))).toMatch(/^Your medical examination has moved to Mar 4, 2027, 9:00.AM\.$/)
    expect(crewMessage(change('Applied', 'HealthFirst'))).toMatch(/ at HealthFirst\.$/)
  })
})
