import { SelectField } from '../../../../../../components/form/SelectField.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey } from '../../../../types/medicalRequest.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../requestDetailsSchema.ts'

/** Requested By: the client's active requesting units. */
export function RequestingUnitField() {
  const { values, setValue, errors, lookups } = useMedicalRequestForm()
  return (
    <SelectField
      id={fieldControlId(FieldKey.RequestingUnitId)}
      label={t('medicalRequests.create.details.requestingUnit.label')}
      placeholder={t('medicalRequests.create.details.requestingUnit.placeholder')}
      options={lookups.requestingUnits.map((unit) => ({ value: String(unit.id), label: unit.name }))}
      value={values.requestingUnitId === null ? '' : String(values.requestingUnitId)}
      onChange={(value) => setValue('requestingUnitId', value === '' ? null : Number(value))}
      required
      requiredText={t('medicalRequests.create.details.requiredText')}
      error={firstError(errors, FieldKey.RequestingUnitId)}
    />
  )
}
