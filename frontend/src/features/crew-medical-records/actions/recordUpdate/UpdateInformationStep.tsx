import type { ReactNode } from 'react'
import { ChangeSummaryTable } from '../../../../components/data/ChangeSummaryTable.tsx'
import { formatDate } from '../../../../utils/format.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { EXTERNAL } from '../../create/recordForm.ts'
import { RecordLimits, type WizardOptions } from '../../create/types.ts'
import { ct } from '../../create/wizardText.ts'
import { codeText } from '../../hub/recordsText.ts'
import type { RecordUpdate, UpdateField } from './types.ts'
import { UpdateChecks } from './UpdateChecks.tsx'
import { fieldText, isExam, typedFields, upt, usualExpiry, type InformationField, type InformationForm } from './updateForm.ts'
import { changeTexts } from './updateText.ts'

type UpdateInformationStepProps = {
  update: RecordUpdate
  options: WizardOptions
  form: InformationForm
  errors: FieldErrors
  today: string
  disabled: boolean
  /** Whether something typed isn't saved, so the checks are about the last version. */
  unsaved: boolean
  onChange: (field: InformationField, value: string) => void
}

const LIMITS: Partial<Record<InformationField, number>> = {
  issuer: RecordLimits.Issuer,
  number: RecordLimits.Number,
  externalProvider: RecordLimits.Provider,
  physicianName: RecordLimits.Physician,
  physicianLicense: RecordLimits.License,
  restrictionSummary: RecordLimits.Restrictions,
  remarks: RecordLimits.Notes,
}
const DATES: readonly string[] = ['issuedOn', 'expiresOn', 'examDate']
const LONG: readonly string[] = ['restrictionSummary', 'remarks']

export function UpdateInformationStep({ update, options, form, errors, today, disabled, unsaved, onChange }: UpdateInformationStepProps) {
  const fields = typedFields(update, form, options)
  const label = (field: string) => codeText('actions.update.fields', field)
  const text = (field: string, value: string | null) => fieldText(field, value, options)
  const usual = form.expiresOn ? null : usualExpiry(form, options)

  const choices = (field: InformationField): { value: string; label: string }[] | null => {
    switch (field) {
      case 'certificateType':
        return options.certificateTypes.map((type) => ({ value: type.code, label: type.name }))
      case 'certificateOutcome':
        return ['Acceptable', 'NotAcceptable'].map((code) => ({ value: code, label: codeText('certificateOutcome', code) }))
      case 'withdrawReason':
        return options.withdrawalReasons.map((code) => ({ value: code, label: codeText('create.held.reasons', code) }))
      case 'fitnessOutcome':
        return options.outcomes.map((code) => ({ value: code, label: codeText('outcome', code) }))
      case 'provider': {
        const known = options.clinics.map((clinic) => ({ value: String(clinic.id), label: clinic.name }))
        // One that isn't offered any more stays on a record that has it.
        const own = update.clinicId !== null && !options.clinics.some((clinic) => clinic.id === update.clinicId)
        const name = update.fields.find((item) => item.field === 'provider')?.updated ?? ''
        return [...known, ...(own ? [{ value: String(update.clinicId), label: name }] : []), { value: EXTERNAL, label: ct('details.external') }]
      }
      default:
        return null
    }
  }

  const control = (field: InformationField, hint?: ReactNode) => {
    const error = errors[field]?.[0]
    const shared = {
      id: field,
      className: 'field__control',
      value: form[field],
      disabled,
      'aria-label': label(field),
      'aria-invalid': error ? (true as const) : undefined,
      'aria-describedby': [hint ? `${field}-hint` : '', error ? `${field}-error` : ''].filter(Boolean).join(' ') || undefined,
      onChange: (event: { target: { value: string } }) => onChange(field, event.target.value),
    }
    const list = choices(field)
    return (
      <div className="field">
        {list ? (
          <select {...shared}>
            <option value="">{upt('information.choose')}</option>
            {list.map((item) => (
              <option key={item.value} value={item.value}>
                {item.label}
              </option>
            ))}
          </select>
        ) : LONG.includes(field) ? (
          <textarea {...shared} rows={3} maxLength={LIMITS[field]} />
        ) : DATES.includes(field) ? (
          <input {...shared} type="date" max={field === 'expiresOn' ? undefined : today} min={field === 'expiresOn' ? form.issuedOn || undefined : undefined} />
        ) : (
          <input {...shared} type="text" maxLength={LIMITS[field]} />
        )}
        {hint ? (
          <p id={`${field}-hint`} className="field__hint">
            {hint}
          </p>
        ) : null}
        {error ? (
          <p id={`${field}-error`} className="field__error">
            {error}
          </p>
        ) : null}
      </div>
    )
  }

  const updatedCell = (item: UpdateField): ReactNode => {
    if (item.field === 'document') return update.type === 'end-use' ? text('document', item.updated) : (text('document', item.updated === 'new-file' ? item.updated : null) ?? <span className="hub__muted">{upt('information.later')}</span>)
    if (!item.editable) return text(item.field, item.updated)
    const field = item.field as InformationField
    if (field === 'provider' && form.provider === EXTERNAL) {
      return (
        <>
          {control('provider')}
          {control('externalProvider', label('externalProvider'))}
        </>
      )
    }
    return control(field, field === 'expiresOn' && usual ? upt('information.usualExpiry', { date: formatDate(usual) }) : undefined)
  }

  const changed = fields.filter((item) => item.changed)
  const fromRequest = isExam(update) && update.fields.some((item) => item.field === 'examDate' && !item.editable)
  return (
    <StepSection title={upt('steps.information')} description={upt(update.type === 'end-use' ? 'information.endUseDescription' : 'information.description')}>
      <ChangeSummaryTable
        {...changeTexts()}
        className="record-update__form"
        caption={upt('information.table')}
        rows={fields.map((item) => ({ id: item.field, label: label(item.field), current: text(item.field, item.current), updated: updatedCell(item), changed: item.changed }))}
      />
      {fromRequest ? <p className="field__hint">{upt('information.fromRequest')}</p> : null}
      <div className="record-update__columns">
        <section>
          <h3 className="record-wizard__heading">{upt('information.changes')}</h3>
          <ChangeSummaryTable
            {...changeTexts()}
            caption={upt('information.changes')}
            rows={changed.map((item) => ({ id: item.field, label: label(item.field), current: text(item.field, item.current), updated: text(item.field, item.updated), changed: true }))}
            empty={<p>{upt('information.noChanges')}</p>}
          />
        </section>
        <UpdateChecks update={update} options={options} withDocuments={false} note={unsaved ? upt('information.validationUnsaved') : null} />
      </div>
    </StepSection>
  )
}
