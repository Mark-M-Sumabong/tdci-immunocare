import { hasText } from '../../../../i18n/i18n.ts'
import { ApiProblem, describeProblem } from '../../../medical-requests/services/http.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { hasErrors } from '../../create/recordForm.ts'
import { upt } from './updateForm.ts'

/** What went wrong, with the way out of it. */
export type UpdateProblem = {
  /** `reload`: it changed meanwhile. `dead`: the draft can only be discarded. */
  kind: 'fields' | 'reload' | 'dead' | 'error'
  text: string
}

const RELOAD = ['stale-version', 'update-submitted', 'update-closed', 'validation-failed']

/** The server names the record by its id; the form has one field for it. */
export function fieldErrorsOf(error: unknown): FieldErrors | null {
  if (!(error instanceof ApiProblem) || error.kind !== 'validation' || !hasErrors(error.fieldErrors)) return null
  const { certificateId, entryId, clinicId, ...fields } = error.fieldErrors
  return { ...fields, ...(certificateId || entryId ? { record: certificateId ?? entryId } : {}), ...(clinicId ? { provider: clinicId } : {}) }
}

export function updateProblem(error: unknown): UpdateProblem {
  if (fieldErrorsOf(error)) return { kind: 'fields', text: upt('problems.fields') }
  if (error instanceof ApiProblem) {
    if (error.code && hasText(`crewMedicalRecords.actions.update.problems.${error.code}`)) {
      return { kind: error.code === 'stale-record' ? 'dead' : RELOAD.includes(error.code) ? 'reload' : 'error', text: upt(`problems.${error.code}`) }
    }
    if (error.kind === 'not-found') return { kind: 'error', text: upt('problems.gone') }
  }
  return { kind: 'error', text: upt('problems.failed', { message: describeProblem(error) }) }
}
