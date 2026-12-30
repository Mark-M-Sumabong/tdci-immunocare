import { describe, expect, it, vi } from 'vitest'
import { readWizardStart, wizardStartQuery } from './renewalUrl.ts'
import { EMPTY_VALUES, toDraftInput } from './wizard/formModel.ts'
import { withRenewal } from './wizard/useDraftSaving.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const crewMember = { id: 8, displayName: 'Sample', employeeNumber: 'CRW-00008', familyName: '', givenName: '', position: '' }

describe('Request Renewal', () => {
  it('starts from the address, unless a draft is open', () => {
    expect(readWizardStart('?renew=8')).toEqual({ kind: 'renew', crewId: 8 })
    expect(readWizardStart('?renew=8&draft=3')).toBeNull()
    expect(readWizardStart('?renew=x')).toBeNull()
    expect(readWizardStart('')).toBeNull()
  })

  it('is kept apart from a start in Workforce Readiness, which names no record', () => {
    expect(readWizardStart('?for=8')).toEqual({ kind: 'for', crewId: 8 })
    expect(readWizardStart('?for=8&renew=9')).toEqual({ kind: 'renew', crewId: 9 })
    expect(readWizardStart('?for=0')).toBeNull()
    expect(readWizardStart(wizardStartQuery({ kind: 'for', crewId: 8 }))).toEqual({ kind: 'for', crewId: 8 })
  })

  it('carries the certificate to renew, only from PEME & Certificates', () => {
    const start = { kind: 'for', crewId: 8, certificate: 'VACCINATION' } as const
    expect(readWizardStart(wizardStartQuery(start))).toEqual(start)
    expect(readWizardStart('?for=8&certificate=x<y')).toEqual({ kind: 'for', crewId: 8 })
    expect(readWizardStart('?renew=8&certificate=VACCINATION')).toEqual({ kind: 'renew', crewId: 8 })
  })

  it('sends the record only for its own crew member', () => {
    const input = toDraftInput({ ...EMPTY_VALUES, crewMember })
    expect(withRenewal(input, { crewId: 8, recordId: 41 })).toEqual({ ...input, renewsRecordId: 41 })
    expect(withRenewal(input, { crewId: 9, recordId: 41 })).toBe(input)
    // Without a renewal the request is sent as it always was.
    expect(withRenewal(input, null)).toBe(input)
    expect(input).not.toHaveProperty('renewsRecordId')
  })
})
