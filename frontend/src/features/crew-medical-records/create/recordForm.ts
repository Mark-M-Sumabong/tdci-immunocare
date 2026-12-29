import { addDays } from '../../../components/calendar/calendarDates.ts'
import { isDay } from '../../../components/data/filterQuery.ts'
import type { FieldErrors } from '../../medical-requests/types/medicalRequest.ts'
import type { CertificateInput } from '../services/certificates.ts'
import { ct } from './wizardText.ts'
import {
  RecordLimits,
  SAVED_STEPS,
  type DraftCertificate,
  type HeldCertificate,
  type RecordDraft,
  type SavedStep,
  type StepValues,
  type WizardCertificateType,
  type WizardMode,
  type WizardOptions,
  type WizardStepId,
} from './types.ts'

// The wizard's form. Pure: the server repeats every rule and has the last word.

/** The linked medical request, with what it fills in. */
export type ChosenRequest = {
  id: number
  number: string
  /** Kept from the record being updated. */
  fixed: boolean
  examDate: string | null
  clinic: string | null
  outcome: string | null
}

export type RecordValues = {
  purpose: string
  purposeOtherText: string
  coverage: string[]
  coverageOtherText: string
  examDate: string
  /** A clinic's id, `external`, or '' when nothing is chosen. */
  clinic: string
  externalProvider: string
  physicianName: string
  physicianLicense: string
  outcome: string
  restrictionSummary: string
  notes: string
  request: ChosenRequest | null
  /** By certificate id: why an update withdraws it; '' while no reason is chosen. */
  withdrawals: Record<number, string>
  noIncidents: boolean
}

export const EXTERNAL = 'external'

const KEYS: Record<SavedStep, readonly (keyof RecordValues)[]> = {
  crew: ['purpose', 'purposeOtherText', 'coverage', 'coverageOtherText'],
  details: ['examDate', 'clinic', 'externalProvider', 'physicianName', 'physicianLicense', 'outcome', 'restrictionSummary', 'notes', 'request'],
  certificates: ['withdrawals'],
  attachments: ['noIncidents'],
}

export function stepOfValue(key: keyof RecordValues): SavedStep {
  return SAVED_STEPS.find((step) => KEYS[step].includes(key)) ?? 'crew'
}

export function stepsOf(mode: WizardMode): WizardStepId[] {
  return mode === 'certificates' ? ['certificates', 'attachments', 'review'] : ['crew', 'details', 'certificates', 'attachments', 'review']
}

export function valuesOf(draft: RecordDraft): RecordValues {
  return {
    purpose: draft.purpose ?? '',
    purposeOtherText: draft.purposeOtherText ?? '',
    coverage: draft.coverage,
    coverageOtherText: draft.coverageOtherText ?? '',
    examDate: draft.examDate ?? '',
    clinic: draft.clinicId !== null ? String(draft.clinicId) : draft.externalProvider ? EXTERNAL : '',
    externalProvider: draft.externalProvider ?? '',
    physicianName: draft.physicianName ?? '',
    physicianLicense: draft.physicianLicense ?? '',
    outcome: draft.outcome ?? '',
    restrictionSummary: draft.restrictionSummary ?? '',
    notes: draft.notes ?? '',
    request: draft.request ? { ...draft.request, examDate: draft.examDate, clinic: draft.clinicName, outcome: draft.outcome } : null,
    withdrawals: Object.fromEntries(draft.currentCertificates.flatMap((held) => (held.withdrawReason ? [[held.id, held.withdrawReason]] : []))),
    noIncidents: draft.noIncidentsDeclared,
  }
}

/** The server's values, except for the steps with changes that aren't saved yet. */
export function mergeValues(draft: RecordDraft, current: RecordValues, unsaved: ReadonlySet<SavedStep>): RecordValues {
  const merged = valuesOf(draft)
  for (const step of unsaved) {
    Object.assign(merged, Object.fromEntries(KEYS[step].map((key) => [key, current[key]])))
  }
  return merged
}

const text = (value: string) => value.trim() || null

/** What PATCH takes for a step: all of its fields. */
export function stepValues(step: SavedStep, values: RecordValues): StepValues {
  switch (step) {
    case 'crew':
      return {
        purpose: text(values.purpose),
        purposeOtherText: values.purpose === 'Other' ? text(values.purposeOtherText) : null,
        coverage: values.coverage,
        coverageOtherText: values.coverage.includes('Other') ? text(values.coverageOtherText) : null,
      }
    case 'details': {
      const shared = { physicianName: text(values.physicianName), physicianLicense: text(values.physicianLicense), notes: text(values.notes) }
      if (values.request) return { ...shared, medicalRequestId: values.request.id }
      return {
        ...shared,
        examDate: values.examDate || null,
        clinicId: values.clinic && values.clinic !== EXTERNAL ? Number(values.clinic) : null,
        externalProvider: values.clinic === EXTERNAL ? text(values.externalProvider) : null,
        outcome: text(values.outcome),
        restrictionSummary: values.outcome === 'FitWithRestrictions' ? text(values.restrictionSummary) : null,
      }
    }
    case 'certificates':
      return { withdrawals: Object.entries(values.withdrawals).map(([id, reason]) => ({ certificateId: Number(id), reason })) }
    case 'attachments':
      return { noIncidentsDeclared: values.noIncidents }
  }
}

/** A step's missing or wrong fields, by the API's field names. */
export function checkStep(step: SavedStep, values: RecordValues, draft: RecordDraft, today: string): FieldErrors {
  const errors: FieldErrors = {}
  const require = (field: string, missing: boolean, message: string) => {
    if (missing) errors[field] = [ct(`errors.${message}`)]
  }
  switch (step) {
    case 'crew':
      require('purpose', !values.purpose, 'purpose')
      require('purposeOtherText', values.purpose === 'Other' && !values.purposeOtherText.trim(), 'specify')
      require('coverage', values.coverage.length === 0, 'coverage')
      require('coverageOtherText', values.coverage.includes('Other') && !values.coverageOtherText.trim(), 'specify')
      return errors
    case 'details':
      require('physicianName', values.physicianLicense.trim() !== '' && !values.physicianName.trim(), 'physician')
      if (values.request) return errors
      require('examDate', !values.examDate, 'examDate')
      require('examDate', values.examDate > today, 'future')
      require('clinicId', !values.clinic, 'clinic')
      require('externalProvider', values.clinic === EXTERNAL && !values.externalProvider.trim(), 'provider')
      require('outcome', !values.outcome, 'outcome')
      require('restrictionSummary', values.outcome === 'FitWithRestrictions' && !values.restrictionSummary.trim(), 'restrictions')
      return errors
    case 'certificates':
      require('certificates', draft.mode === 'certificates' && draft.certificates.length === 0, 'certificates')
      require('withdrawals', Object.values(values.withdrawals).some((reason) => !reason), 'withdrawReason')
      return errors
    case 'attachments':
      return errors
  }
}

export const hasErrors = (errors: FieldErrors) => Object.values(errors).some((messages) => messages && messages.length > 0)

/** How far a reopened draft has come: the first step with something missing, or the validation step. */
export function firstUnfinished(draft: RecordDraft, today: string): number {
  const steps = stepsOf(draft.mode)
  const values = valuesOf(draft)
  const open = steps.findIndex((step) => step === 'attachments' || (step !== 'review' && hasErrors(checkStep(step, values, draft, today))))
  return Math.max(open, 0)
}

/** Whether nothing was entered yet, so the draft can go without asking. An update starts filled in. */
export function isUntouched(draft: RecordDraft, values: RecordValues): boolean {
  return (
    draft.mode !== 'update' &&
    draft.certificates.length === 0 &&
    draft.attachments.length === 0 &&
    !values.purpose &&
    (draft.mode === 'certificates' || values.coverage.length === 0) &&
    !values.examDate &&
    !values.clinic &&
    !values.outcome &&
    !values.request &&
    ![values.physicianName, values.physicianLicense, values.notes].some((value) => value.trim())
  )
}

/** `date` some months later; the last day of a shorter month, as the server counts. */
export function addMonths(date: string, months: number): string {
  const [year, month, day] = date.split('-').map(Number)
  const first = new Date(Date.UTC(year, month - 1 + months, 1))
  const last = new Date(Date.UTC(first.getUTCFullYear(), first.getUTCMonth() + 1, 0)).getUTCDate()
  return addDays(first.toISOString().slice(0, 10), Math.min(day, last) - 1)
}

/** The expiry the server fills in when it is left empty, and the latest it accepts; null for no rule. */
export function expiryRule(type: WizardCertificateType | undefined, issuedOn: string, purpose: string, options: WizardOptions): { usual: string | null; latest: string | null } {
  if (!type || !isDay(issuedOn)) return { usual: null, latest: null }
  const rule = type.usesClearanceValidity
    ? (options.clearanceValidity.find((item) => item.purpose === (purpose || null)) ?? options.clearanceValidity.find((item) => item.purpose === null))
    : type
  const after = (months: number | null | undefined) => (months ? addMonths(issuedOn, months) : null)
  return { usual: after(rule?.defaultMonths), latest: after(rule?.maxMonths) }
}

export type CertificateValues = CertificateInput

export const EMPTY_CERTIFICATE: CertificateValues = {
  typeCode: '',
  issuer: '',
  number: '',
  issuedOn: '',
  expiresOn: '',
  outcome: '',
  replacesCertificateId: null,
  file: null,
  removeFile: false,
}

export function certificateValues(certificate: DraftCertificate): CertificateValues {
  return {
    ...EMPTY_CERTIFICATE,
    typeCode: certificate.typeCode,
    issuer: certificate.issuer ?? '',
    number: certificate.number ?? '',
    issuedOn: certificate.issuedOn,
    expiresOn: certificate.expiresOn ?? '',
    outcome: certificate.outcome ?? '',
    replacesCertificateId: certificate.replacesCertificateId,
  }
}

/** A new certificate in place of one the crew member holds. Its number and dates are the new one's own. */
export function replacementFor(held: HeldCertificate): CertificateValues {
  return { ...EMPTY_CERTIFICATE, typeCode: held.typeCode, issuer: held.issuer ?? '', replacesCertificateId: held.id }
}

export function checkCertificate(values: CertificateValues, type: WizardCertificateType | undefined, usualExpiry: string | null, today: string): FieldErrors {
  const errors: FieldErrors = {}
  const require = (field: string, missing: boolean, message: string) => {
    if (missing) errors[field] = [ct(`errors.${message}`)]
  }
  require('typeCode', !values.typeCode, 'type')
  require('issuer', !values.issuer.trim(), 'issuer')
  require('issuedOn', !values.issuedOn, 'issuedOn')
  require('issuedOn', values.issuedOn > today, 'future')
  require('expiresOn', Boolean(type?.needsExpiry) && !values.expiresOn && !usualExpiry && Boolean(values.issuedOn), 'expiresOn')
  require('expiresOn', values.expiresOn !== '' && values.issuedOn !== '' && values.expiresOn < values.issuedOn, 'beforeIssue')
  require('outcome', Boolean(type?.needsOutcome) && !values.outcome, 'certificateOutcome')
  return errors
}

export const CERTIFICATE_CATEGORIES = ['all', 'required', 'vaccination', 'clearance', 'special', 'other'] as const
export type CertificateCategory = (typeof CERTIFICATE_CATEGORIES)[number]

const CATEGORY_OF: Record<string, CertificateCategory> = {
  VACCINATION: 'vaccination',
  FIT_TO_WORK_CLEARANCE: 'clearance',
  MEDICAL_CERTIFICATE: 'clearance',
  DRUG_ALCOHOL_TEST: 'special',
  SPECIAL_EXAM: 'special',
}

/** `required` is what this crew member needs, whatever its kind. */
export function inCategory(typeCode: string, category: CertificateCategory, required: readonly string[]): boolean {
  if (category === 'all') return true
  return category === 'required' ? required.includes(typeCode) : (CATEGORY_OF[typeCode] ?? 'other') === category
}

/** What `/crew-medical-records/new` was opened for. */
export type WizardStart = { draftId: number } | { draftId: null; mode: WizardMode; crewId: number | null; entryId: number | null }

const readId = (value: string | null) => (value && /^[1-9]\d{0,8}$/.test(value) ? Number(value) : null)

export function readWizardStart(search: string): WizardStart {
  const params = new URLSearchParams(search)
  const draftId = readId(params.get('draft'))
  if (draftId) return { draftId }
  const mode = params.get('mode')
  return {
    draftId: null,
    mode: mode === 'update' || mode === 'certificates' ? mode : 'create',
    crewId: readId(params.get('crew')),
    entryId: readId(params.get('entry')),
  }
}

export const CERTIFICATE_LIMITS = { issuer: RecordLimits.Issuer, number: RecordLimits.Number } as const
