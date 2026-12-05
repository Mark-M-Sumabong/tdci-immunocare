import { SelectField } from '../../../../../../components/form/SelectField.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey } from '../../../../types/medicalRequest.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../requestDetailsSchema.ts'

/** Purpose: the client's active purposes (PEME, Fit-to-Work, …). */
export function PurposeField() {
  const { values, setValue, errors, lookups } = useMedicalRequestForm()
  return (
    <SelectField
      id={fieldControlId(FieldKey.PurposeId)}
      label={t('medicalRequests.create.details.purpose.label')}
      placeholder={t('medicalRequests.create.details.purpose.placeholder')}
      options={lookups.purposes.map((purpose) => ({ value: String(purpose.id), label: purpose.name }))}
      value={values.purposeId === null ? '' : String(values.purposeId)}
      onChange={(value) => setValue('purposeId', value === '' ? null : Number(value))}
      required
      requiredText={t('medicalRequests.create.details.requiredText')}
      error={firstError(errors, FieldKey.PurposeId)}
    />
  )
}
