import { CalendarCheck, CirclePlus, HeartPulse, Microscope, Stethoscope, Syringe, type LucideIcon } from 'lucide-react'
import { SelectableCardGroup } from '../../../../../../components/form/SelectableCardGroup.tsx'
import { TextField } from '../../../../../../components/form/TextField.tsx'
import type { RadioOption } from '../../../../../../components/form/radioGroup.ts'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey, Limits } from '../../../../types/medicalRequest.ts'
import { firstError, needsOtherText } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../../RequestDetailsStep/requestDetailsSchema.ts'

/** Icons for the standard service codes; a client's own service types get the generic one. */
const ICONS: Record<string, LucideIcon> = {
  PEME: Stethoscope,
  'FIT-TO-WORK': HeartPulse,
  PERIODIC: CalendarCheck,
  VACCINATION: Syringe,
  DIAGNOSTIC: Microscope,
  OTHER: CirclePlus,
}

/**
 * "Select Medical Service(s)": the client's active service types as cards, any number of them. A service that needs
 * a description ("Other Medical") asks for it (required to move on, at most 200 characters). Unchecking every
 * service clears the package, which needs at least its own services.
 */
export function ServiceTypesField() {
  const { values, setValue, errors, lookups, serviceCoverage } = useMedicalRequestForm()
  const options: RadioOption<string>[] = lookups.serviceTypes.map((type) => {
    const Icon = ICONS[type.code] ?? Stethoscope
    return { value: String(type.id), label: type.name, description: type.description ?? undefined, icon: <Icon size={18} /> }
  })

  return (
    <>
      <SelectableCardGroup
        multiple
        name={fieldControlId(FieldKey.ServiceTypeIds)}
        label={t('medicalRequests.create.serviceCoverage.services.label')}
        options={options}
        value={values.serviceTypeIds.map(String)}
        onChange={(ids) => {
          const next = ids.map(Number)
          setValue('serviceTypeIds', next)
          if (next.length === 0) {
            serviceCoverage.clearPackage()
          }
        }}
        columns={3}
        required
        requiredText={t('medicalRequests.create.details.requiredText')}
        hint={t('medicalRequests.create.serviceCoverage.services.hint')}
        error={firstError(errors, FieldKey.ServiceTypeIds)}
      />
      {needsOtherText(values.serviceTypeIds, lookups.serviceTypes) ? (
        <TextField
          id={fieldControlId(FieldKey.OtherServiceText)}
          label={t('medicalRequests.create.serviceCoverage.services.otherText.label')}
          placeholder={t('medicalRequests.create.serviceCoverage.services.otherText.placeholder')}
          value={values.otherServiceText}
          onChange={(text) => setValue('otherServiceText', text)}
          maxLength={Limits.OtherServiceText}
          required
          requiredText={t('medicalRequests.create.details.requiredText')}
          error={firstError(errors, FieldKey.OtherServiceText)}
        />
      ) : null}
    </>
  )
}
