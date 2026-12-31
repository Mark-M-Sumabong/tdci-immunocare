import type { ImpactCheck } from '../../../medical-requests/detail/actions/types.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { checkCertificate, expiryRule, type CertificateValues } from '../../create/recordForm.ts'
import type { RecordDraft, RecordValidation, WizardCertificateType, WizardOptions } from '../../create/types.ts'
import { checkLines, checkText } from '../../create/wizardText.ts'
import { rt } from '../../hub/recordsText.ts'

// The dialog's rules. Pure: the server repeats every one and has the last word.

/** A text under `crewMedicalRecords.actions.upload.*`. */
export const ut = (key: string, options?: Record<string, unknown>) => rt(`actions.upload.${key}`, options)

export const UPLOAD_STEPS = ['file', 'details', 'validation', 'complete'] as const

const SIGNATURES = [
  { name: 'PDF', bytes: [0x25, 0x50, 0x44, 0x46, 0x2d] },
  { name: 'JPG', bytes: [0xff, 0xd8, 0xff] },
  { name: 'PNG', bytes: [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a] },
] as const

/** What the file really is, by its first bytes; null for anything that isn't accepted. The server checks again. */
export async function fileFormat(file: Blob): Promise<string | null> {
  const start = new Uint8Array(await file.slice(0, 8).arrayBuffer())
  return SIGNATURES.find(({ bytes }) => bytes.every((byte, index) => start[index] === byte))?.name ?? null
}

/** The dialog handles one certificate. An older draft with more opens in the wizard, which can show it whole. */
export const needsWizard = (draft: RecordDraft) => draft.certificates.length > 1 || draft.attachments.length > 0

/** A change of the form. The expiry date follows the validity rules until the user types another. */
export function changeCertificate(values: CertificateValues, change: Partial<CertificateValues>, options: WizardOptions): CertificateValues {
  const usual = ({ typeCode, issuedOn }: CertificateValues) => {
    const type = options.certificateTypes.find((item) => item.code === typeCode)
    return type?.needsExpiry ? (expiryRule(type, issuedOn, '', options).usual ?? '') : ''
  }
  const next = { ...values, ...change }
  const untouched = !values.expiresOn || values.expiresOn === usual(values)
  return change.expiresOn === undefined && untouched ? { ...next, expiresOn: usual(next) } : next
}

/** `complete` is Upload & Validate. Save as Draft only needs what the server can't store a certificate without. */
export function checkUpload(values: CertificateValues, type: WizardCertificateType | undefined, today: string, hasFile: boolean, complete: boolean): FieldErrors {
  const errors = checkCertificate(values, type, null, today)
  if (!complete) return errors.expiresOn && !values.expiresOn ? { ...errors, expiresOn: undefined } : errors
  return {
    ...errors,
    ...(values.number.trim() ? {} : { number: [ut('errors.number')] }),
    ...(hasFile ? {} : { file: [ut('errors.file')] }),
  }
}

/** Passed checks about an examination, which a certificate on its own doesn't have. */
const ABOUT_EXAMS = ['same-exam.ok', 'conflict.ok']

/** The server's checks, after what this dialog asked for itself. */
export function uploadChecks(validation: RecordValidation): ImpactCheck[] {
  return [{ key: 'details', status: 'pass' }, ...checkLines(validation.checks).filter((check) => !ABOUT_EXAMS.includes(check.key))]
}

export function uploadCheckText(check: ImpactCheck, draft: RecordDraft, types: readonly WizardCertificateType[]): string {
  if (check.key === 'details') return ut('check.details', { type: draft.certificates[0]?.typeName ?? '' })
  if (check.key === 'completeness.ok') return ut('check.requirements', { crew: [draft.crew.rank, draft.crew.vessel?.name].filter(Boolean).join(', ') })
  return checkText(check, types)
}
