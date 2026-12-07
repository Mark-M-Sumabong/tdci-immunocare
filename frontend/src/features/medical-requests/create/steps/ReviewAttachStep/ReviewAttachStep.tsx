import { useEffect, useId } from 'react'
import { t } from '../../../../../i18n/i18n.ts'
import { useMedicalRequestForm } from '../../wizard/MedicalRequestFormContext.ts'
import type { StepProps } from '../../wizard/wizardConfig.ts'
import { RemarksField } from '../RequestDetailsStep/fields/RemarksField.tsx'
import { StepSection } from '../StepSection.tsx'
import { AttachDocuments } from './AttachDocuments.tsx'
import { ReviewSummary } from './ReviewSummary.tsx'
import './ReviewAttachStep.css'

/**
 * Step 4: Review & Attach (section 13). The saved request read-only with an Edit link per group, the supporting
 * documents, and the remarks (the same field as Step 1's). Save as Draft saves the remarks; Next saves them and
 * moves on only when every readiness rule passes (the Submission Readiness panel shows them).
 */
export function ReviewAttachStep({ goToStep }: StepProps) {
  const { reviewAttach, draft } = useMedicalRequestForm()
  const { open } = reviewAttach
  const reviewHeadingId = useId()
  const remarksHeadingId = useId()

  useEffect(() => open(), [open])

  return (
    <StepSection title={t('medicalRequests.create.reviewAttach.title')} description={t('medicalRequests.create.reviewAttach.description')}>
      <div className="review-attach">
        <section className="review-attach__section" aria-labelledby={reviewHeadingId}>
          <h3 id={reviewHeadingId} className="review-attach__heading">
            {t('medicalRequests.create.reviewAttach.review.title')}
          </h3>
          <ReviewSummary goToStep={goToStep} disabled={reviewAttach.uploading} />
        </section>
        <AttachDocuments disabled={draft === null} />
        <section className="review-attach__section" aria-labelledby={remarksHeadingId}>
          <h3 id={remarksHeadingId} className="review-attach__heading">
            {t('medicalRequests.create.reviewAttach.remarks.title')}
          </h3>
          <p className="review-attach__note">{t('medicalRequests.create.reviewAttach.remarks.shared')}</p>
          <RemarksField />
        </section>
      </div>
    </StepSection>
  )
}
