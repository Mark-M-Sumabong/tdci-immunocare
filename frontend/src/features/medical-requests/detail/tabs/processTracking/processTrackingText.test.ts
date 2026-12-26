import { describe, expect, it } from 'vitest'
import { remarkText, rowName } from './processTrackingText.ts'

describe('sub-event rows', () => {
  it('names a sub-event by its key and a step by its own name', () => {
    expect(rowName({ kind: 'subEvent', name: 'subEvents.reschedule' })).toBe('Reschedule Request')
    expect(rowName({ kind: 'subEvent', name: 'subEvents.something-new' })).toBe('Change request')
    expect(rowName({ kind: 'step', name: 'Clinic Scheduling' })).toBe('Clinic Scheduling')
  })

  it('says where it stands, with the level when there is one', () => {
    expect(rowName({ kind: 'subEvent', name: 'subEvents.assignment' })).toBe('Responsible person')
    expect(rowName({ kind: 'subEvent', name: 'subEvents.crew-reminder' })).toBe('Reminder to crew')
    expect(remarkText({ key: 'subEvents.activity.assigned', params: { name: 'Ana Reyes' } })).toBe('Assigned to Ana Reyes')
    expect(remarkText({ key: 'subEvents.activity.queued' })).toBe('Queued')
    expect(remarkText({ key: 'subEvents.status.in-process' })).toBe('In process')
    expect(remarkText({ key: 'subEvents.status.in-process', params: { level: '2' } })).toBe('In process at level 2')
    expect(remarkText({ key: 'subEvents.status.rejected', params: { level: '1' } })).toBe('Rejected')
  })
})
