import type { ImpactCheck, ImpactStatus } from '../../medical-requests/detail/actions/types.ts'
import { UPLOAD_ERROR_CODES, uploadErrorText, type UploadErrorCode } from '../../medical-requests/create/steps/ReviewAttachStep/reviewAttachSchema.ts'
import { ApiProblem, describeProblem } from '../../medical-requests/services/http.ts'
import type { StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { hasText } from '../../../i18n/i18n.ts'
import { formatDate } from '../../../utils/format.ts'
import { codeText, rt } from '../hub/recordsText.ts'
import type { RecordCheck, WizardCertificateType } from './types.ts'

/** A text under `crewMedicalRecords.create.*`. */
export const ct = (key: string, options?: Record<string, unknown>) => rt(`create.${key}`, options)

export const DRAFT_CERTIFICATE_TONES: Record<string, StatusTone> = { valid: 'success', expiring: 'warning', expired: 'danger', problem: 'danger' }
export const LEVEL_TONES: Record<string, StatusTone> = { pass: 'success', warn: 'warning', fail: 'danger' }
export const READINESS_TONES: Record<string, StatusTone> = {
  'ready-for-onboarding': 'success',
  'ready-with-restrictions': 'warning',
  'not-ready': 'danger',
  expired: 'danger',
}

/** What was typed for "Other", else the purpose's name in the wizard. */
export function purposeName(purpose: string, otherText: string): string {
  return purpose === 'Other' && otherText.trim() ? otherText.trim() : codeText('create.purpose', purpose)
}

export function coverageName(coverage: string, otherText: string | null = null): string {
  return coverage === 'Other' && otherText?.trim() ? otherText.trim() : codeText('create.coverage', coverage)
}

/** The server's checks as lines of the shared checklist. */
export function checkLines(checks: readonly RecordCheck[]): ImpactCheck[] {
  return checks.map((check) => ({ key: check.messageKey, status: check.level as ImpactStatus, params: check.params }))
}

/** A check's sentence; its codes are shown by name. */
export function checkText(check: ImpactCheck, types: readonly WizardCertificateType[]): string {
  const { type, coverage, step, latest, ...rest } = check.params ?? {}
  const key = `validation.${check.key}`
  if (!hasText(`crewMedicalRecords.${key}`)) return ct(`check.unknown.${check.status}`)
  return rt(key, {
    ...rest,
    type: types.find((item) => item.code === type)?.name ?? type,
    coverage: coverage ? coverageName(coverage) : '',
    step: step ? codeText('create.steps', step) : '',
    latest: latest ? formatDate(latest) : '',
  })
}

const MAX_FILES_CODE = 'too-many-files'

/** Why a file was refused, in this screen's words. */
export function fileErrorText(reason: UploadErrorCode | unknown): string {
  const code = reason instanceof ApiProblem ? reason.code : typeof reason === 'string' ? reason : null
  if (code === MAX_FILES_CODE) return ct('files.tooMany')
  if (UPLOAD_ERROR_CODES.some((known) => known === code)) return uploadErrorText(code)
  if (reason instanceof ApiProblem) return reason.fieldErrors.file?.[0] ?? Object.values(reason.fieldErrors)[0]?.[0] ?? reason.message
  return describeProblem(reason)
}
