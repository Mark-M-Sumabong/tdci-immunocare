import { describe, expect, it } from 'vitest'
import { FieldKey } from '../../types/medicalRequest.ts'
import { validateClinicSchedule } from '../steps/ClinicScheduleStep/clinicScheduleSchema.ts'
import { currentProblem, type DraftProblem } from './draftProblem.ts'

describe('currentProblem', () => {
  const problem: DraftProblem = { kind: 'fix-fields', message: 'Check the 2 highlighted fields before saving.', counted: true }

  it('counts the fields still to fix and goes away with the last one', () => {
    expect(currentProblem(problem, { a: ['x'], b: ['y'] })?.message).toBe('Check the 2 highlighted fields before saving.')
    expect(currentProblem(problem, { a: undefined, b: ['y'] })?.message).toBe('Check the highlighted field before saving.')
    expect(currentProblem(problem, { a: undefined, b: undefined })).toBeNull()
  })

  it('keeps a refusal that named no field, and every other problem', () => {
    const unnamed: DraftProblem = { ...problem, counted: false }
    const failed: DraftProblem = { kind: 'error', message: 'Failed' }
    expect(currentProblem(unnamed, {})).toBe(unnamed)
    expect(currentProblem(failed, {})).toBe(failed)
    expect(currentProblem(null, { a: ['x'] })).toBeNull()
  })
})

describe('validateClinicSchedule', () => {
  const empty = { clinic: null, appointmentDate: '', appointmentStartTime: '', scheduleWarningsAcknowledged: false }
  const clinic = { id: 1 } as unknown as NonNullable<Parameters<typeof validateClinicSchedule>[0]['clinic']>

  it('asks for the clinic alone first, then for the date and time', () => {
    expect(Object.keys(validateClinicSchedule(empty, 'advance', []))).toEqual([FieldKey.ClinicId])
    expect(Object.keys(validateClinicSchedule({ ...empty, clinic }, 'advance', []))).toEqual([FieldKey.AppointmentDate, FieldKey.AppointmentStartTime])
    expect(validateClinicSchedule(empty, 'draft', [])).toEqual({})
  })
})
