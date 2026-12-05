import { t } from '../../../../../i18n/i18n.ts'
import { StepPlaceholder } from '../StepPlaceholder.tsx'

/** Step 5 (planned): submit the request for processing. */
export function SubmitStep() {
  return (
    <StepPlaceholder
      title={t('medicalRequests.create.steps.submit.label')}
      description={t('medicalRequests.create.placeholder.submit')}
    />
  )
}
