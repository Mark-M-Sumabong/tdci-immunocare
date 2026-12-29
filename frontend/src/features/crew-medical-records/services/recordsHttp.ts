import { t } from '../../../i18n/i18n.ts'
import { ApiProblem, requestBlob, requestFile, requestJson, requestNoContent } from '../../medical-requests/services/http.ts'

const BASE = '/api/crew-medical-records'

export type Query = Record<string, string | number | null | undefined>
type Options = Omit<NonNullable<Parameters<typeof requestJson>[1]>, 'base'>

/** A refusal reads as one about medical records; the shared client's text is about medical requests. */
async function refusalNamed<T>(answer: Promise<T>): Promise<T> {
  try {
    return await answer
  } catch (error) {
    if (error instanceof ApiProblem && error.kind === 'forbidden') {
      throw new ApiProblem('forbidden', error.status, t('crewMedicalRecords.refused'), { traceId: error.traceId, code: error.code })
    }
    throw error
  }
}

export const recordsJson = <T>(path: string, options: Options = {}) => refusalNamed(requestJson<T>(path, { ...options, base: BASE }))
export const recordsBlob = (path: string, options: Options = {}) => refusalNamed(requestBlob(path, { ...options, base: BASE }))
export const recordsFile = (path: string, options: Options = {}) => refusalNamed(requestFile(path, { ...options, base: BASE }))
/** For an answer without a body (204). */
export const recordsDone = (path: string, options: Options = {}) => refusalNamed(requestNoContent(path, { ...options, base: BASE }))
