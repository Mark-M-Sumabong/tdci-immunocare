import { describe, expect, it, vi } from 'vitest'
import { impactText, nextStep } from '../actionText.ts'
import type { ChangeReason, ImpactCheck } from '../types.ts'
import { cancellationImpact, initialForm, payloadOf, sameForm, validateForm } from './cancellationForm.ts'

vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const dates = { earliestEffectiveDate: '2026-12-28', latestEffectiveDate: '2027-01-12', chargesMayApply: false }
const reasons: ChangeReason[] = [
  { code: 'duplicate-request', name: 'Duplicate request', requiresNote: false },
  { code: 'other', name: 'Other', requiresNote: true },
]
const form = { reasonCode: 'duplicate-request', effectiveDate: '2026-12-28', reasonText: '', chargesAcknowledged: false }

describe('cancellation form', () => {
  it('starts today, or with the draft as it was saved', () => {
    expect(initialForm(null, dates)).toEqual({ ...form, reasonCode: '' })
    const payload = { scope: 'entire', effectiveDate: null, chargesAcknowledged: true }
    const draft = initialForm({ payload, reasonCode: 'other', reasonText: 'Vessel sold' }, dates)
    expect(draft).toEqual({ reasonCode: 'other', effectiveDate: '', reasonText: 'Vessel sold', chargesAcknowledged: true })
    expect(payloadOf(draft)).toEqual(payload)
    expect(sameForm(draft, { ...draft, reasonText: ' Vessel sold ' })).toBe(true)
    expect(sameForm(draft, { ...draft, chargesAcknowledged: false })).toBe(false)
  })

  it('needs a reason and a date from today up to the appointment', () => {
    expect(validateForm(form, dates, reasons)).toEqual({})
    expect(Object.keys(validateForm({ ...form, reasonCode: '', effectiveDate: '' }, dates, reasons))).toEqual(['reasonCode', 'effectiveDate'])
    expect(validateForm({ ...form, effectiveDate: '2026-12-27' }, dates, reasons).effectiveDate).toBe('Choose today or a later date.')
    expect(validateForm({ ...form, effectiveDate: '2027-01-12' }, dates, reasons)).toEqual({})
    expect(validateForm({ ...form, effectiveDate: '2027-01-13' }, dates, reasons).effectiveDate).toBe('Choose a date up to the appointment.')
    expect(validateForm({ ...form, effectiveDate: '2027-06-01' }, { ...dates, latestEffectiveDate: null }, reasons)).toEqual({})
  })

  it('needs a justification for some reasons, and with the charges once the examination has started', () => {
    expect(Object.keys(validateForm({ ...form, reasonCode: 'other', reasonText: '  ' }, dates, reasons))).toEqual(['reasonText'])
    const started = { ...dates, chargesMayApply: true }
    expect(Object.keys(validateForm(form, started, reasons))).toEqual(['reasonText', 'chargesAcknowledged'])
    expect(validateForm({ ...form, reasonText: 'Vessel sold', chargesAcknowledged: true }, started, reasons)).toEqual({})
  })
})

describe('cancellation impact', () => {
  const texts = (checks: ImpactCheck[]) => cancellationImpact(checks).map(impactText)

  it('writes out every check, with and without an appointment', () => {
    const scheduled = texts([
      { key: 'clinic-schedule', status: 'pass', params: { clinic: 'HealthFirst', date: '2027-01-12', time: '09:00' } },
      { key: 'examination', status: 'pass', params: { state: 'not-started' } },
      { key: 'cost', status: 'warn', params: { charges: 'not-available' } },
      { key: 'sla', status: 'pass', params: { outcome: 'cancelled' } },
      { key: 'resources', status: 'pass', params: { slot: 'released' } },
    ])
    expect(scheduled[0]).toBe('The appointment at HealthFirst on Jan 12, 2027, 9:00 AM is given up.')
    expect(scheduled[4]).toBe('The clinic slot becomes free for someone else.')
    const others = texts([
      { key: 'clinic-schedule', status: 'pass', params: {} },
      { key: 'examination', status: 'warn', params: { state: 'in-progress' } },
      { key: 'resources', status: 'pass', params: { slot: 'none' } },
    ])
    expect(others[0]).toBe('There is no appointment to give up.')
    expect(others[2]).toBe('No clinic slot becomes free.')
    for (const text of [...scheduled, ...others]) {
      expect(text).not.toMatch(/A check|\{\{/)
    }
  })
})

describe('next action', () => {
  it('says when the cancellation, or its reopening, is completed', () => {
    expect(nextStep({ kind: 'Cancellation', status: 'Applied', approval: null }).heading).toBe('Request Cancellation Completed')
    expect(nextStep({ kind: 'Reopen', status: 'Applied', approval: null }).heading).toBe('Request reopened')
    expect(nextStep({ kind: 'Edit', status: 'Applied', approval: null }).heading).toBe('Change applied')
  })
})
