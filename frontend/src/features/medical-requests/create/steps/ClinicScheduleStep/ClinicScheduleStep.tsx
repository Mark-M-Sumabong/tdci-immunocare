import { t } from '../../../../../i18n/i18n.ts'
import { StepPlaceholder } from '../StepPlaceholder.tsx'

/** Step 3 (planned): the accredited clinic and the appointment. */
export function ClinicScheduleStep() {
  return (
    <StepPlaceholder
      title={t('medicalRequests.create.steps.clinicSchedule.label')}
      description={t('medicalRequests.create.placeholder.clinicSchedule')}
    />
  )
}
