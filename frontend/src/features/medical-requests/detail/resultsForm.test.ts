import { describe, expect, it } from 'vitest'
import type { CorrectionOptions } from '../types/requestDetail.ts'
import { correctedFields, rebasedForm, recordedForm, testsOf, type ResultsForm } from './resultsForm.ts'

const ZONE = 'Asia/Manila'

const correction: CorrectionOptions = {
  version: 44,
  checkedInAt: '2026-12-15T02:05:10Z',
  timeZoneId: ZONE,
  reasons: [{ code: 'entry-error', name: 'Entry error' }],
  recorded: {
    procedures: [
      { id: 101, resultCode: 'normal', resultName: 'Normal', resultStatus: 'Cleared' },
      { id: 104, resultCode: 'inconclusive', resultName: 'Inconclusive', resultStatus: 'Flagged' },
    ],
    medicalResult: 'FitWithRestrictions',
    clearance: 'ConditionallyCleared',
    restrictionSummary: 'No work at heights.',
    releasedAt: '2026-12-15T07:00:42Z',
    validUntil: '2027-12-15',
    documentIds: [501, 502],
  },
  options: {
    procedures: [
      { id: 101, name: 'Physical', kind: 'Examination', status: 'Completed', codes: [{ code: 'normal', name: 'Normal', suggestedStatus: 'Cleared' }, { code: 'abnormal', name: 'Abnormal', suggestedStatus: 'Flagged' }] },
      { id: 103, name: 'Evaluation', kind: 'Evaluation', status: 'Completed', codes: [] },
      { id: 104, name: 'Chest X-ray', kind: 'Imaging', status: 'Completed', codes: [{ code: 'normal', name: 'Normal', suggestedStatus: 'Cleared' }] },
    ],
    validity: { defaultMonths: 12, maxMonths: 24 },
    clearances: { FitToWork: ['Cleared'], Unfit: ['NotCleared'] },
    restrictionSummaryMaxLength: 500,
  },
}

const form = (more: Partial<ResultsForm> = {}): ResultsForm => ({ ...recordedForm(correction, ZONE), ...more })
const sent = (more: Partial<ResultsForm>, releasedAt: string | null = '2026-12-15T07:00:00.000Z') =>
  correctedFields(form(more), correction, ZONE, releasedAt)

describe('the form a correction opens with', () => {
  it('shows the recorded values, the release time on the clinic’s clock', () => {
    expect(form()).toEqual({
      rows: { 101: { resultCode: 'normal', resultStatus: 'Cleared' }, 104: { resultCode: 'inconclusive', resultStatus: 'Flagged' } },
      medicalResult: 'FitWithRestrictions',
      clearance: 'ConditionallyCleared',
      summary: 'No work at heights.',
      releasedAt: '2026-12-15T15:00',
      validUntil: '2027-12-15',
      documentIds: [501, 502],
    })
  })

  it('still offers a recorded code that was deactivated, and leaves the evaluation out', () => {
    const tests = testsOf(correction.options, correction)
    expect(tests.map((test) => test.id)).toEqual([101, 104])
    expect(tests[1].codes.map((code) => code.name)).toEqual(['Normal', 'Inconclusive'])
    expect(testsOf(correction.options, null)[1].codes).toHaveLength(1)
  })
})

describe('what a correction sends', () => {
  it('sends nothing for an untouched form: the release time’s seconds are no change', () => {
    expect(sent({})).toEqual({})
    expect(sent({ summary: ' No work at heights. ', documentIds: [502, 501] })).toEqual({})
  })

  it('sends only the changed test', () => {
    expect(sent({ rows: { ...form().rows, 101: { resultCode: 'abnormal', resultStatus: 'Flagged' } } })).toEqual({
      procedures: [{ id: 101, resultCode: 'abnormal', resultStatus: 'Flagged' }],
    })
  })

  it('sends each changed detail', () => {
    expect(sent({ releasedAt: '2026-12-15T14:00', validUntil: '2027-06-15', summary: 'No night duty.', documentIds: [501] }, '2026-12-15T06:00:00.000Z')).toEqual({
      releasedAt: '2026-12-15T06:00:00.000Z',
      validUntil: '2027-06-15',
      restrictionSummary: 'No night duty.',
      documentIds: [501],
    })
  })

  it('leaves out details the new outcome doesn’t have, even when edited before', () => {
    expect(sent({ medicalResult: 'Unfit', clearance: 'NotCleared', summary: 'Edited', validUntil: '2027-01-01' })).toEqual({
      medicalResult: 'Unfit',
      clearance: 'NotCleared',
    })
  })
})

describe('after someone else changed the results', () => {
  const latest: CorrectionOptions = {
    ...correction,
    version: 45,
    recorded: {
      ...correction.recorded,
      procedures: [{ ...correction.recorded.procedures[0], resultCode: 'abnormal', resultStatus: 'Flagged' }, correction.recorded.procedures[1]],
      medicalResult: 'Unfit',
      clearance: 'NotCleared',
      restrictionSummary: null,
      validUntil: null,
    },
  }

  it('an untouched form takes the latest values', () => {
    expect(rebasedForm(form(), correction, latest, ZONE)).toEqual(recordedForm(latest, ZONE))
  })

  it('keeps what the user changed, and the result with its clearance', () => {
    const mine = form({
      rows: { ...form().rows, 104: { resultCode: 'normal', resultStatus: 'Cleared' } },
      clearance: 'NotCleared',
      documentIds: [501],
    })
    expect(rebasedForm(mine, correction, latest, ZONE)).toMatchObject({
      rows: { 101: { resultCode: 'abnormal' }, 104: { resultCode: 'normal' } },
      medicalResult: 'FitWithRestrictions',
      clearance: 'NotCleared',
      documentIds: [501],
    })
  })
})
