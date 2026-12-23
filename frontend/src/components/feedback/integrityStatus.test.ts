import { describe, expect, it } from 'vitest'
import { integrityState } from './integrityStatus.ts'

const check = { outcome: 'Verified', checkedAt: '2026-12-23T06:00:00Z', recordsChecked: 30, headSeq: 30 }

describe('integrityState', () => {
  it('is verified only with a stored passing check', () => {
    expect(integrityState({ enabled: true, latest: check, newerRecords: 4 })).toEqual({
      kind: 'verified',
      checkedAt: check.checkedAt,
      newerRecords: 4,
    })
    expect(integrityState({ enabled: true, latest: null, newerRecords: 30 })).toEqual({ kind: 'not-verified' })
    expect(integrityState({ enabled: true, latest: { ...check, outcome: 'verified' }, newerRecords: 0 })).toEqual({ kind: 'not-verified' })
    expect(integrityState({ enabled: true, latest: { ...check, outcome: 'Running' }, newerRecords: 0 })).toEqual({ kind: 'not-verified' })
  })

  it('names the record a failed check stopped at', () => {
    expect(integrityState({ enabled: true, latest: { ...check, outcome: 'Failed', failedSeq: 12, failureKind: 'Changed' }, newerRecords: 0 })).toEqual({
      kind: 'failed',
      checkedAt: check.checkedAt,
      failedSeq: 12,
      failureKind: 'Changed',
    })
    expect(integrityState({ enabled: true, latest: { ...check, outcome: 'Failed', failedSeq: null }, newerRecords: 0 })).toEqual({ kind: 'not-verified' })
  })

  it('is not enabled without data or when switched off, even with a passing check', () => {
    expect(integrityState(null)).toEqual({ kind: 'not-enabled' })
    expect(integrityState({ enabled: false, latest: check, newerRecords: 0 })).toEqual({ kind: 'not-enabled' })
  })
})
