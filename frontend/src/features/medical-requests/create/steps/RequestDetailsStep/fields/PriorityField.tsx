import { PillRadioGroup } from '../../../../../../components/form/PillRadioGroup.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey, MEDICAL_REQUEST_PRIORITIES, type MedicalRequestPriority } from '../../../../types/medicalRequest.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../requestDetailsSchema.ts'

/** Priority pills; the form starts on Standard. */
export function PriorityField() {
  const { values, setValue, errors } = useMedicalRequestForm()
  return (
    <PillRadioGroup<MedicalRequestPriority>
      name={fieldControlId(FieldKey.Priority)}
      label={t('medicalRequests.create.details.priority.label')}
      options={MEDICAL_REQUEST_PRIORITIES.map((priority) => ({
        value: priority,
        label: t(`medicalRequests.create.details.priority.${priority}`),
      }))}
      value={values.priority}
      onChange={(priority) => setValue('priority', priority)}
      required
      requiredText={t('medicalRequests.create.details.requiredText')}
      error={firstError(errors, FieldKey.Priority)}
    />
  )
}
