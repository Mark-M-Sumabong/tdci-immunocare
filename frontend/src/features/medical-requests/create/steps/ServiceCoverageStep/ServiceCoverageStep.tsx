import { t } from '../../../../../i18n/i18n.ts'
import { StepPlaceholder } from '../StepPlaceholder.tsx'

/** Step 2 (planned): the services and tests requested, and what the company covers. */
export function ServiceCoverageStep() {
  return (
    <StepPlaceholder
      title={t('medicalRequests.create.steps.serviceCoverage.label')}
      description={t('medicalRequests.create.placeholder.serviceCoverage')}
    />
  )
}
