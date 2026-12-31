import { hasText } from '../../../../i18n/i18n.ts'
import { formatDate } from '../../../../utils/format.ts'
import type { ImpactCheck } from '../../../medical-requests/detail/actions/types.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { EXTERNAL, expiryRule, hasErrors } from '../../create/recordForm.ts'
import type { WizardOptions } from '../../create/types.ts'
import { checkLines, checkText, ct } from '../../create/wizardText.ts'
import { codeText, rt } from '../../hub/recordsText.ts'
import type { RecordUpdate, SavedUpdateStep, UpdateField, UpdateOptions, UpdateType, UpdateValues } from './types.ts'

// The update's form. Pure: the server repeats every rule and has the last word.

/** A text under `crewMedicalRecords.actions.update.*`. */
export const upt = (key: string, options?: Record<string, unknown>) => rt(`actions.update.${key}`, options)

/** What `/crew-medical-records/updates/new` was opened for, or which update. */
export type UpdatePageStart =
  | { id: number }
  | { id: null; crewId: number | null; type: UpdateType | null; certificateId: number | null; entryId: number | null; fromId: number | null }

const readId = (value: string | null) => (value && /^[1-9]\d{0,8}$/.test(value) ? Number(value) : null)

export function readUpdateStart(id: number | null, search: string): UpdatePageStart {
  if (id !== null) return { id }
  const params = new URLSearchParams(search)
  const type = params.get('type')
  return {
    id: null,
    crewId: readId(params.get('crew')),
    type: type === 'update' || type === 'add' || type === 'correct' || type === 'end-use' ? type : null,
    certificateId: readId(params.get('certificate')),
    entryId: readId(params.get('entry')),
    fromId: readId(params.get('from')),
  }
}

/** What is updated, before there is a draft. `record` is `certificate:12` or `examination:3`. */
export type Choice = { type: UpdateType | ''; record: string }
export type RequestForm = { reasonCode: string; neededBy: string; priority: string; deploymentId: string; closesRequest: boolean }

const INFORMATION = [
  'certificateType',
  'issuer',
  'number',
  'issuedOn',
  'expiresOn',
  'certificateOutcome',
  'withdrawReason',
  'examDate',
  'provider',
  'externalProvider',
  'physicianName',
  'physicianLicense',
  'fitnessOutcome',
  'restrictionSummary',
  'remarks',
] as const
export type InformationField = (typeof INFORMATION)[number]
/** All as text, '' for empty. `provider` is a clinic's id or `external`. */
export type InformationForm = Record<InformationField, string>

export const recordKey = (kind: string, id: number) => `${kind}:${id}`
export const isExam = (update: RecordUpdate) => update.subject.kind === 'examination'

export function requestForm(update: RecordUpdate | null): RequestForm {
  return {
    reasonCode: update?.reasonCode ?? '',
    neededBy: update?.neededBy ?? '',
    priority: update?.priority ?? 'normal',
    deploymentId: update?.deployment ? String(update.deployment.id) : '',
    closesRequest: update?.closesRequest ?? false,
  }
}

export function informationForm(update: RecordUpdate | null): InformationForm {
  const form = Object.fromEntries(INFORMATION.map((field) => [field, update?.fields.find((item) => item.field === field)?.updated ?? ''])) as InformationForm
  const provider = form.provider
  form.externalProvider = update?.clinicId == null ? provider : ''
  form.provider = update?.clinicId != null ? String(update.clinicId) : provider ? EXTERNAL : ''
  return form
}

const text = (value: string) => value.trim() || null

export function requestValues(form: RequestForm): UpdateValues {
  return {
    reasonCode: text(form.reasonCode),
    neededBy: form.neededBy || null,
    priority: form.priority || null,
    deploymentId: form.deploymentId ? Number(form.deploymentId) : null,
    closesRequest: form.closesRequest,
  }
}

export function informationValues(update: RecordUpdate, form: InformationForm): UpdateValues {
  const remarks = text(form.remarks)
  if (update.type === 'end-use') return { withdrawReason: form.withdrawReason || null, remarks }
  if (isExam(update)) {
    return {
      examDate: form.examDate || null,
      clinicId: form.provider && form.provider !== EXTERNAL ? Number(form.provider) : null,
      externalProvider: form.provider === EXTERNAL ? text(form.externalProvider) : null,
      physicianName: text(form.physicianName),
      physicianLicense: text(form.physicianLicense),
      fitnessOutcome: form.fitnessOutcome || null,
      restrictionSummary: form.fitnessOutcome === 'FitWithRestrictions' ? text(form.restrictionSummary) : null,
      remarks,
    }
  }
  return {
    certificateType: form.certificateType || null,
    issuer: text(form.issuer),
    number: text(form.number),
    issuedOn: form.issuedOn || null,
    expiresOn: form.expiresOn || null,
    certificateOutcome: form.certificateOutcome || null,
    remarks,
  }
}

const typeOf = (form: InformationForm, options: WizardOptions) => options.certificateTypes.find((item) => item.code === form.certificateType)

/** Before and after with what is typed now: the server's fields, plus the ones the choices bring with them. */
export function typedFields(update: RecordUpdate, form: InformationForm, options: WizardOptions): UpdateField[] {
  const clinic = options.clinics.find((item) => String(item.id) === form.provider)?.name
  const typed = (item: UpdateField): string | null => {
    if (!item.editable || item.field === 'document') return item.updated
    if (item.field === 'provider') {
      // A clinic that isn't offered any more keeps the name the server sent.
      return form.provider === EXTERNAL ? text(form.externalProvider) : form.provider ? (clinic ?? (form.provider === String(update.clinicId) ? item.updated : null)) : null
    }
    if (item.field === 'restrictionSummary' && form.fitnessOutcome !== 'FitWithRestrictions') return null
    return text(form[item.field as InformationField])
  }
  const fields = update.fields
    .map((item) => {
      const updated = typed(item)
      return { ...item, updated, changed: (item.current ?? '') !== (updated ?? '') || (item.field === 'document' && item.changed) }
    })
    .filter((item) => item.field !== 'restrictionSummary' || item.current !== null || form.fitnessOutcome === 'FitWithRestrictions')
  const needsOutcome = !isExam(update) && update.type !== 'end-use' && typeOf(form, options)?.needsOutcome
  if (needsOutcome && !fields.some((item) => item.field === 'certificateOutcome')) {
    const updated = form.certificateOutcome || null
    fields.splice(fields.findIndex((item) => item.field === 'expiresOn') + 1, 0, { field: 'certificateOutcome', current: null, updated, changed: updated !== null, editable: true })
  }
  return fields
}

/** A field's value as shown; null when there is none. */
export function fieldText(field: string, value: string | null, options: WizardOptions | null): string | null {
  if (value === null || value === '') return null
  switch (field) {
    case 'certificateType':
      return options?.certificateTypes.find((type) => type.code === value)?.name ?? codeText('actions.update.certificateTypes', value)
    case 'issuedOn':
    case 'expiresOn':
    case 'examDate':
      return formatDate(value)
    case 'certificateOutcome':
      return codeText('certificateOutcome', value)
    case 'fitnessOutcome':
      return codeText('outcome', value)
    case 'withdrawReason':
      return codeText('create.held.reasons', value)
    case 'document':
      return codeText('actions.update.document', value)
    default:
      return value
  }
}

/** The server fills this in when the expiry is left empty. */
export function usualExpiry(form: InformationForm, options: WizardOptions): string | null {
  const type = typeOf(form, options)
  return type?.needsExpiry ? expiryRule(type, form.issuedOn, '', options).usual : null
}

type Require = (field: string, missing: boolean, message: string) => void
const collect = (work: (require: Require) => void): FieldErrors => {
  const errors: FieldErrors = {}
  work((field, missing, message) => {
    if (missing) errors[field] ??= [message]
  })
  return errors
}

export function checkChoice(choice: Choice): FieldErrors {
  return collect((require) => {
    require('type', !choice.type, upt('errors.type'))
    require('record', choice.type !== 'add' && !choice.record, upt('errors.record'))
  })
}

export function checkRequest(form: RequestForm, today: string): FieldErrors {
  return collect((require) => {
    require('reasonCode', !form.reasonCode, upt('errors.reason'))
    require('neededBy', !form.neededBy, upt('errors.neededBy'))
    require('neededBy', form.neededBy < today, upt('errors.past'))
    require('priority', !form.priority, upt('errors.priority'))
  })
}

export function checkInformation(update: RecordUpdate, form: InformationForm, options: WizardOptions, today: string): FieldErrors {
  return collect((require) => {
    if (update.type === 'end-use') {
      require('withdrawReason', !form.withdrawReason, upt('errors.endUse'))
      return
    }
    const editable = (field: string) => update.fields.some((item) => item.field === field && item.editable)
    if (isExam(update)) {
      require('physicianName', form.physicianLicense.trim() !== '' && !form.physicianName.trim(), ct('errors.physician'))
      if (!editable('examDate')) return
      require('examDate', !form.examDate, ct('errors.examDate'))
      require('examDate', form.examDate > today, ct('errors.future'))
      require('provider', !form.provider, ct('errors.clinic'))
      require('externalProvider', form.provider === EXTERNAL && !form.externalProvider.trim(), ct('errors.provider'))
      require('fitnessOutcome', !form.fitnessOutcome, ct('errors.outcome'))
      require('restrictionSummary', form.fitnessOutcome === 'FitWithRestrictions' && !form.restrictionSummary.trim(), ct('errors.restrictions'))
      return
    }
    const type = typeOf(form, options)
    require('certificateType', !form.certificateType, ct('errors.type'))
    require('issuer', !form.issuer.trim(), ct('errors.issuer'))
    require('issuedOn', !form.issuedOn, ct('errors.issuedOn'))
    require('issuedOn', form.issuedOn > today, ct('errors.future'))
    require('expiresOn', Boolean(type?.needsExpiry) && !form.expiresOn && !usualExpiry(form, options) && Boolean(form.issuedOn), ct('errors.expiresOn'))
    require('expiresOn', form.expiresOn !== '' && form.issuedOn !== '' && form.expiresOn < form.issuedOn, ct('errors.beforeIssue'))
    require('certificateOutcome', Boolean(type?.needsOutcome) && !form.certificateOutcome, ct('errors.certificateOutcome'))
  })
}

/** What a draft may leave empty: only what is there but wrong stops it. */
export function wrongOnly(errors: FieldErrors, form: Record<string, unknown>): FieldErrors {
  return Object.fromEntries(Object.entries(errors).filter(([field]) => form[field]))
}

export const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b)

/** How far a reopened draft has come. */
export function firstOpenStep(update: RecordUpdate, options: WizardOptions, today: string): SavedUpdateStep | 'documents' {
  if (hasErrors(checkRequest(requestForm(update), today))) return 'request'
  const untouched = !update.fields.some((item) => item.changed && item.field !== 'document')
  return untouched || hasErrors(checkInformation(update, informationForm(update), options, today)) ? 'information' : 'documents'
}

/** The records an update type can be about. */
export function recordsFor(type: UpdateType | '', options: UpdateOptions) {
  return type === '' || type === 'add' ? [] : options.records.filter((record) => record.types.includes(type))
}

// ---- Checks ----

/** Passed checks that say nothing about an update: what a record covers, and that an examination is a new one. */
const NOT_ABOUT_UPDATES = ['completeness.ok', 'same-exam.ok']

/** The server's checks. Step 2 leaves out the documents: they come in the next step. */
export function updateChecks(update: RecordUpdate, withDocuments: boolean): ImpactCheck[] {
  const checks = (update.validation?.checks ?? []).filter((check) => withDocuments || check.rule !== 'documents')
  return checkLines(checks).filter((check) => !NOT_ABOUT_UPDATES.includes(check.key) && (isExam(update) || check.key !== 'conflict.ok'))
}

export function updateCheckText(check: ImpactCheck, options: WizardOptions | null): string {
  const own = `actions.update.checks.${check.key}`
  if (hasText(`crewMedicalRecords.${own}`)) {
    const { issued, joining, type } = check.params ?? {}
    return rt(own, { issued: issued ? formatDate(issued) : '', joining: joining ? formatDate(joining) : '', type: fieldText('certificateType', type ?? null, options) ?? '' })
  }
  return checkText(check, options?.certificateTypes ?? [])
}

export const uploadedCount = (update: RecordUpdate) => update.requirements.filter((item) => item.uploaded).length

/** The rule-based Insights of step 3. */
export function insights(update: RecordUpdate): ImpactCheck[] {
  const [uploaded, required] = [uploadedCount(update), update.requirements.length]
  const checks = update.validation?.checks ?? []
  const problem = uploaded < required || checks.some((check) => check.messageKey === 'dates.expired')
  const ready = update.validation !== null && update.validation.result !== 'fail'
  return [
    { key: required === 0 ? 'none-required' : 'uploaded', status: uploaded < required ? 'fail' : 'pass', params: { uploaded: String(uploaded), required: String(required) } },
    { key: problem ? 'missing-or-expired' : 'nothing-missing', status: problem ? 'warn' : 'pass' },
    { key: ready ? 'ready' : 'not-ready', status: ready ? 'pass' : 'fail' },
  ]
}

/** The name of what is updated, e.g. "Medical Certificate" or "Examination CMR-2026-000001". */
export function subjectName(update: RecordUpdate): string {
  if (isExam(update)) return upt('exam', { number: update.subject.recordNumber ?? '' })
  return update.subject.name ?? upt('newCertificate')
}
