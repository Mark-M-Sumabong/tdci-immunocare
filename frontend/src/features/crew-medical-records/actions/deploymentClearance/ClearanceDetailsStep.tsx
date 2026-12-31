import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../../components/form/TextareaWithCounter.tsx'
import { TextField } from '../../../../components/form/TextField.tsx'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { latestValidUntil, MAX_RESTRICTIONS, type ClearanceForm } from './clearanceForm.ts'
import { clt, dayText, officerText } from './clearanceText.ts'
import type { ClearanceReadiness } from './types.ts'

type ClearanceDetailsStepProps = {
  options: ClearanceReadiness
  form: ClearanceForm
  errors: FieldErrors
  disabled: boolean
  onChange: (patch: Partial<ClearanceForm>) => void
  onValidFrom: (validFrom: string) => void
}

/** Step 2: until when, the restrictions, and who decides. */
export function ClearanceDetailsStep({ options, form, errors, disabled, onChange, onValidFrom }: ClearanceDetailsStepProps) {
  const latest = form.validFrom ? latestValidUntil(options, form.validFrom) : null
  const { approvers } = options
  return (
    <StepSection title={clt('steps.details')} description={clt('details.description')}>
      <div className="record-wizard__fields">
        <TextField
          id="validFrom"
          type="date"
          label={clt('details.validFrom')}
          required
          requiredText={clt('required')}
          min={options.today}
          disabled={disabled}
          value={form.validFrom}
          onChange={onValidFrom}
          error={errors.validFrom?.[0]}
        />
        <TextField
          id="validUntil"
          type="date"
          label={clt('details.validUntil')}
          required
          requiredText={clt('required')}
          min={form.validFrom || options.today}
          max={latest ?? undefined}
          disabled={disabled}
          hint={latest ? clt('details.latest', { date: dayText(latest), months: options.maxMonths }) : undefined}
          value={form.validUntil}
          onChange={(validUntil) => onChange({ validUntil })}
          error={errors.validUntil?.[0]}
        />
      </div>
      {form.endDate && form.validUntil && form.validUntil < form.endDate ? (
        <InfoCallout tone="warning">
          <p>{clt('details.endsEarly', { date: dayText(form.endDate) })}</p>
        </InfoCallout>
      ) : null}
      {form.joinDate && form.validFrom > form.joinDate ? (
        <InfoCallout tone="warning">
          <p>{clt('details.startsLate', { date: dayText(form.joinDate) })}</p>
        </InfoCallout>
      ) : null}
      {options.readiness.withRestrictions ? (
        <TextareaWithCounter
          id="restrictions"
          label={clt('details.restrictions')}
          required
          requiredText={clt('required')}
          rows={3}
          maxLength={MAX_RESTRICTIONS}
          disabled={disabled}
          hint={clt('details.restrictionsHint')}
          value={form.restrictions}
          onChange={(restrictions) => onChange({ restrictions })}
          error={errors.restrictions?.[0]}
        />
      ) : null}
      {approvers.length === 0 ? (
        <InfoCallout tone="warning" title={clt('details.approver')}>
          <p>{clt('details.noApprovers')}</p>
        </InfoCallout>
      ) : (
        <SelectField
          id="approverId"
          label={clt('details.approver')}
          placeholder={clt('details.chooseApprover')}
          required
          requiredText={clt('required')}
          disabled={disabled}
          hint={clt('details.approverHint')}
          options={approvers.map((officer) => ({ value: String(officer.id), label: officerText(officer.name, officer.title) }))}
          value={form.approverId}
          onChange={(approverId) => onChange({ approverId })}
          error={errors.approverId?.[0]}
        />
      )}
    </StepSection>
  )
}
