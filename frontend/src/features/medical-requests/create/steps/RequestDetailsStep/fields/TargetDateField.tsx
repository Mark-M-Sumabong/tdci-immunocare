import { TextField } from '../../../../../../components/form/TextField.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey } from '../../../../types/medicalRequest.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../requestDetailsSchema.ts'

/** Target Completion Date: today or later (the browser's date picker starts at today). */
export function TargetDateField() {
  const { values, setValue, errors, today } = useMedicalRequestForm()
  return (
    <TextField
      id={fieldControlId(FieldKey.TargetCompletionDate)}
      type="date"
      label={t('medicalRequests.create.details.targetDate.label')}
      hint={t('medicalRequests.create.details.targetDate.hint')}
      value={values.targetCompletionDate}
      onChange={(date) => setValue('targetCompletionDate', date)}
      min={today}
      required
      requiredText={t('medicalRequests.create.details.requiredText')}
      error={firstError(errors, FieldKey.TargetCompletionDate)}
    />
  )
}
