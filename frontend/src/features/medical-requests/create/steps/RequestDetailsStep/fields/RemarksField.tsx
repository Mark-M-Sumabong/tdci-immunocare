import { TextareaWithCounter } from '../../../../../../components/form/TextareaWithCounter.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey, Limits } from '../../../../types/medicalRequest.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../requestDetailsSchema.ts'

/** Remarks (optional, at most 500 characters). */
export function RemarksField() {
  const { values, setValue, errors } = useMedicalRequestForm()
  return (
    <TextareaWithCounter
      id={fieldControlId(FieldKey.Remarks)}
      label={t('medicalRequests.create.details.remarks.label')}
      placeholder={t('medicalRequests.create.details.remarks.placeholder')}
      value={values.remarks}
      onChange={(remarks) => setValue('remarks', remarks)}
      maxLength={Limits.Remarks}
      error={firstError(errors, FieldKey.Remarks)}
      formatCount={(used, max) => t('medicalRequests.create.details.remarks.count', { used, max })}
      formatRemaining={(left) => t('medicalRequests.create.details.remarks.remaining', { count: left })}
    />
  )
}
