import { t } from '../../../../../i18n/i18n.ts'
import { ApiProblem } from '../../../services/index.ts'
import { describeProblem } from '../../../services/http.ts'
import { AttachmentLimits, FieldKey, Limits, type FieldErrors } from '../../../types/medicalRequest.ts'
import type { MedicalRequestValues } from '../../wizard/formModel.ts'

/** The upload refusals the screen has its own text for: the API's `code`s (section 13.10). */
export const UPLOAD_ERROR_CODES = [
  'file-required',
  'file-type',
  'file-too-large',
  'file-empty',
  'file-corrupt',
  'file-duplicate',
  'file-rejected',
  'too-many-files',
  'document-type',
] as const

export type UploadErrorCode = (typeof UPLOAD_ERROR_CODES)[number]

function isUploadErrorCode(code: string | null): code is UploadErrorCode {
  return code !== null && (UPLOAD_ERROR_CODES as readonly string[]).includes(code)
}

const EXTENSIONS = ['.pdf', '.jpg', '.jpeg', '.png']
const TYPES = ['application/pdf', 'image/jpeg', 'image/png']

/**
 * The browser's own checks, to answer before uploading (the API repeats them and also reads the file's content, so a
 * renamed program is refused there). The type passes when either the name or the browser's type looks right, since
 * some systems give no type.
 */
export function checkFile(file: File): UploadErrorCode | null {
  if (file.size === 0) {
    return 'file-empty'
  }
  if (file.size > AttachmentLimits.MaxFileBytes) {
    return 'file-too-large'
  }
  const name = file.name.toLowerCase()
  const typeOk = TYPES.includes(file.type) || (file.type === '' && EXTENSIONS.some((ext) => name.endsWith(ext)))
  return typeOk ? null : 'file-type'
}

/** A file's refusal as the screen says it: by `code` when known, otherwise the API's own message. */
export function uploadErrorText(reason: UploadErrorCode | unknown): string {
  if (typeof reason === 'string' && isUploadErrorCode(reason)) {
    return t(`medicalRequests.create.reviewAttach.errors.${reason}`)
  }
  if (reason instanceof ApiProblem) {
    if (reason.kind === 'validation' && isUploadErrorCode(reason.code)) {
      return t(`medicalRequests.create.reviewAttach.errors.${reason.code}`)
    }
    if (reason.kind === 'validation') {
      return reason.fieldErrors[FieldKey.File]?.[0] ?? reason.fieldErrors[FieldKey.DocumentTypeId]?.[0] ?? reason.message
    }
    if (reason.kind === 'conflict' && reason.conflictCode === 'not-a-draft') {
      return t('medicalRequests.create.problems.notADraft')
    }
    if (reason.kind === 'not-found') {
      return t('medicalRequests.create.reviewAttach.errors.notFound')
    }
    if (reason.kind === 'forbidden') {
      return t('medicalRequests.create.problems.forbidden')
    }
  }
  return t('medicalRequests.create.reviewAttach.errors.failed', { message: describeProblem(reason) })
}

/** Step 4's own field: the remarks, at most 500 characters (the same rule as Step 1's). */
export function validateReviewAttach(values: MedicalRequestValues): FieldErrors {
  return values.remarks.trim().length > Limits.Remarks ? { [FieldKey.Remarks]: [t('medicalRequests.create.validation.tooLong', { max: Limits.Remarks })] } : {}
}
