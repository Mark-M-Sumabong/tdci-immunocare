import { describe, expect, it, vi } from 'vitest'
import { readRenewalFromUrl } from './renewalUrl.ts'
import { EMPTY_VALUES, toDraftInput } from './wizard/formModel.ts'
import { withRenewal } from './wizard/useDraftSaving.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const crewMember = { id: 8, displayName: 'Sample', employeeNumber: 'CRW-00008', familyName: '', givenName: '', position: '' }

describe('Request Renewal', () => {
  it('starts from the address, unless a draft is open', () => {
    expect(readRenewalFromUrl('?renew=8')).toBe(8)
    expect(readRenewalFromUrl('?renew=8&draft=3')).toBeNull()
    expect(readRenewalFromUrl('?renew=x')).toBeNull()
    expect(readRenewalFromUrl('')).toBeNull()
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
