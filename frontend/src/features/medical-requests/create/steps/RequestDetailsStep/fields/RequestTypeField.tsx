import { CirclePlus, ClipboardPlus, FlaskConical, Stethoscope } from 'lucide-react'
import { SelectableCardGroup } from '../../../../../../components/form/SelectableCardGroup.tsx'
import { TextField } from '../../../../../../components/form/TextField.tsx'
import type { RadioOption } from '../../../../../../components/form/radioGroup.ts'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey, Limits, MEDICAL_REQUEST_KINDS, type MedicalRequestKind } from '../../../../types/medicalRequest.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../requestDetailsSchema.ts'

const ICONS: Record<MedicalRequestKind, typeof Stethoscope> = {
  MedicalService: Stethoscope,
  FollowUp: ClipboardPlus,
  AdditionalTest: FlaskConical,
  Other: CirclePlus,
}

/** Request Type cards; "Other" asks for a short description (required, at most 200 characters). */
export function RequestTypeField() {
  const { values, setValue, errors } = useMedicalRequestForm()
  const options: RadioOption<MedicalRequestKind>[] = MEDICAL_REQUEST_KINDS.map((kind) => {
    const Icon = ICONS[kind]
    return {
      value: kind,
      label: t(`medicalRequests.create.details.requestType.${kind}.label`),
      description: t(`medicalRequests.create.details.requestType.${kind}.description`),
      icon: <Icon size={18} />,
    }
  })

  return (
    <>
      <SelectableCardGroup
        name={fieldControlId(FieldKey.RequestType)}
        label={t('medicalRequests.create.details.requestType.label')}
        options={options}
        value={values.requestType}
        onChange={(kind) => setValue('requestType', kind)}
        required
        requiredText={t('medicalRequests.create.details.requiredText')}
        error={firstError(errors, FieldKey.RequestType)}
      />
      {values.requestType === 'Other' ? (
        <TextField
          id={fieldControlId(FieldKey.RequestTypeOtherText)}
          label={t('medicalRequests.create.details.requestType.otherText.label')}
          placeholder={t('medicalRequests.create.details.requestType.otherText.placeholder')}
          value={values.requestTypeOtherText}
          onChange={(text) => setValue('requestTypeOtherText', text)}
          maxLength={Limits.RequestTypeOtherText}
          required
          requiredText={t('medicalRequests.create.details.requiredText')}
          error={firstError(errors, FieldKey.RequestTypeOtherText)}
        />
      ) : null}
    </>
  )
}
