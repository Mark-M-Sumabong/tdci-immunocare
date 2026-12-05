import { t } from '../../../../../i18n/i18n.ts'
import { StepPlaceholder } from '../StepPlaceholder.tsx'

/** Step 4 (planned): check everything and attach supporting documents. */
export function ReviewAttachStep() {
  return (
    <StepPlaceholder
      title={t('medicalRequests.create.steps.reviewAttach.label')}
      description={t('medicalRequests.create.placeholder.reviewAttach')}
    />
  )
}
