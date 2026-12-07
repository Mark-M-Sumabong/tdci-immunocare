import { Permission, hasPermission } from '../../../../../auth/permissions.ts'
import { useSession } from '../../../../../auth/sessionContext.ts'
import { t } from '../../../../../i18n/i18n.ts'
import type { StepProps } from '../../wizard/wizardConfig.ts'
import { StepSection } from '../StepSection.tsx'
import { PreSubmitReview } from './PreSubmitReview.tsx'

/**
 * Step 5: Submit Request (section 14). Before submitting it is the final check (PreSubmitReview). A successful
 * submission replaces the address with the request's submitted page (SubmittedPage, which shows
 * SubmissionConfirmation), so the wizard never shows the confirmation itself.
 */
export function SubmitStep({ goToStep }: StepProps) {
  const { user } = useSession()
  return (
    <StepSection title={t('medicalRequests.create.submit.title')} description={t('medicalRequests.create.submit.description')}>
      <PreSubmitReview goToStep={goToStep} canSubmit={hasPermission(user.permissions, Permission.MedicalRequestsSubmit)} />
    </StepSection>
  )
}
