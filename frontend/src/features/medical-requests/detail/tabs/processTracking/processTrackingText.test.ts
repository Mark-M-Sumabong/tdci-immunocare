import { describe, expect, it } from 'vitest'
import { remarkText, rowName } from './processTrackingText.ts'

describe('sub-event rows', () => {
  it('names a sub-event by its key and a step by its own name', () => {
    expect(rowName({ kind: 'subEvent', name: 'subEvents.reschedule' })).toBe('Reschedule Request')
    expect(rowName({ kind: 'subEvent', name: 'subEvents.something-new' })).toBe('Change request')
    expect(rowName({ kind: 'step', name: 'Clinic Scheduling' })).toBe('Clinic Scheduling')
  })

  it('says where it stands, with the level when there is one', () => {
    expect(remarkText({ key: 'subEvents.status.in-process' })).toBe('In process')
    expect(remarkText({ key: 'subEvents.status.in-process', params: { level: '2' } })).toBe('In process at level 2')
    expect(remarkText({ key: 'subEvents.status.rejected', params: { level: '1' } })).toBe('Rejected')
  })
})
