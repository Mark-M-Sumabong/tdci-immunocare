import { toZonedInputValue } from '../../../utils/zonedDateTime.ts'
import {
  clearanceHasValidity,
  type CorrectionOptions,
  type MedicalClearance,
  type MedicalResult,
  type ProcedureResultInput,
  type ResultOptions,
  type ResultsCorrectionInput,
  type ResultStatus,
} from '../types/requestDetail.ts'

// What the results dialog holds, and how a correction starts from the recorded values and sends only what changed
// (medical-request-detail.md, section 12, R7).

/** One test as the form holds it. */
export type ResultsRow = { resultCode: string; resultStatus: ResultStatus | '' }

export type ResultsForm = {
  /** By procedure id. */
  rows: Record<number, ResultsRow>
  medicalResult: MedicalResult | ''
  clearance: MedicalClearance | ''
  summary: string
  /** On the clinic's clock, as a datetime-local value. */
  releasedAt: string
  validUntil: string
  documentIds: number[]
}

/** What a correction changes; a field left out keeps its recorded value. */
export type CorrectedFields = Omit<ResultsCorrectionInput, 'version' | 'reasonCode'>

export type ResultsTest = ResultOptions['procedures'][number]

/**
 * The tests that take a result. When correcting, a recorded code that was deactivated since is still offered for its
 * test, so the form shows it; the server keeps it while the test isn't changed.
 */
export function testsOf(options: ResultOptions, correction: CorrectionOptions | null): ResultsTest[] {
  return options.procedures
    .map((test) => {
      const recorded = correction?.recorded.procedures.find((result) => result.id === test.id)
      if (!recorded || test.codes.some((code) => code.code === recorded.resultCode)) {
        return test
      }
      return { ...test, codes: [...test.codes, { code: recorded.resultCode, name: recorded.resultName, suggestedStatus: recorded.resultStatus }] }
    })
    .filter((test) => test.codes.length > 0)
}

/** The form as it opens for a correction: the recorded values. */
export function recordedForm({ recorded }: CorrectionOptions, zone: string): ResultsForm {
  return {
    rows: Object.fromEntries(recorded.procedures.map(({ id, resultCode, resultStatus }) => [id, { resultCode, resultStatus }])),
    medicalResult: recorded.medicalResult,
    clearance: recorded.clearance,
    summary: recorded.restrictionSummary ?? '',
    releasedAt: toZonedInputValue(recorded.releasedAt, zone) ?? '',
    validUntil: recorded.validUntil ?? '',
    documentIds: recorded.documentIds,
  }
}

function sameRow(a: ResultsRow | undefined, b: ResultsRow | undefined): boolean {
  return a?.resultCode === b?.resultCode && a?.resultStatus === b?.resultStatus
}

function sameIds(a: readonly number[], b: readonly number[]): boolean {
  return a.length === b.length && a.every((id) => b.includes(id))
}

/**
 * Only what differs from the recorded values. The release time is compared as the field shows it, without its seconds,
 * so leaving it alone never sends it. A restriction summary or Valid Until the outcome doesn't have is left out: the
 * server drops the recorded one. `releasedAt` is the field's instant (null when it isn't a time).
 */
export function correctedFields(form: ResultsForm, correction: CorrectionOptions, zone: string, releasedAt: string | null): CorrectedFields {
  const recorded = recordedForm(correction, zone)
  const fields: CorrectedFields = {}
  const procedures = Object.entries(form.rows).flatMap(([id, row]): ProcedureResultInput[] =>
    row.resultStatus === '' || sameRow(row, recorded.rows[Number(id)])
      ? []
      : [{ id: Number(id), resultCode: row.resultCode, resultStatus: row.resultStatus }],
  )
  if (procedures.length > 0) {
    fields.procedures = procedures
  }
  if (form.medicalResult !== '' && form.medicalResult !== recorded.medicalResult) {
    fields.medicalResult = form.medicalResult
  }
  if (form.clearance !== '' && form.clearance !== recorded.clearance) {
    fields.clearance = form.clearance
  }
  if (form.medicalResult === 'FitWithRestrictions' && form.summary.trim() !== recorded.summary) {
    fields.restrictionSummary = form.summary.trim()
  }
  if (releasedAt !== null && form.releasedAt !== recorded.releasedAt) {
    fields.releasedAt = releasedAt
  }
  if (form.clearance !== '' && clearanceHasValidity(form.clearance) && form.validUntil !== recorded.validUntil) {
    fields.validUntil = form.validUntil
  }
  if (!sameIds(form.documentIds, recorded.documentIds)) {
    fields.documentIds = form.documentIds
  }
  return fields
}

/**
 * The form after someone else changed the results: what the user changed stays, everything else takes the latest
 * recorded value. The result and its clearance go together, so they never end up as a pair nobody chose.
 */
export function rebasedForm(form: ResultsForm, before: CorrectionOptions, latest: CorrectionOptions, zone: string): ResultsForm {
  const old = recordedForm(before, zone)
  const next = recordedForm(latest, zone)
  const outcomeKept = form.medicalResult === old.medicalResult && form.clearance === old.clearance
  return {
    rows: Object.fromEntries(
      Object.entries(next.rows).map(([key, row]) => {
        const mine = form.rows[Number(key)]
        return [key, mine && !sameRow(mine, old.rows[Number(key)]) ? mine : row]
      }),
    ),
    medicalResult: outcomeKept ? next.medicalResult : form.medicalResult,
    clearance: outcomeKept ? next.clearance : form.clearance,
    summary: form.summary === old.summary ? next.summary : form.summary,
    releasedAt: form.releasedAt === old.releasedAt ? next.releasedAt : form.releasedAt,
    validUntil: form.validUntil === old.validUntil ? next.validUntil : form.validUntil,
    documentIds: sameIds(form.documentIds, old.documentIds) ? next.documentIds : form.documentIds,
  }
}
