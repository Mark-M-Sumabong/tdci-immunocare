import { SuccessBanner } from '../../../../../components/feedback/SuccessBanner.tsx'
import { t } from '../../../../../i18n/i18n.ts'
import type { SubmissionConfirmation as Confirmation } from '../../../types/medicalRequest.ts'
import { NextStepsTimeline } from './NextStepsTimeline.tsx'
import { RequestCard } from './RequestCard.tsx'
import '../ReviewAttachStep/ReviewAttachStep.css'
import './SubmitStep.css'

/**
 * Step 5 after submitting (section 14.2, state 2): the success banner, the request card and the Next Steps timeline.
 * The banner says what is true now: the request waits for the clinic to confirm (nothing is sent to clinics yet,
 * TODO(clinic-integration)).
 */
export function SubmissionConfirmation({ request }: { request: Confirmation }) {
  return (
    <div className="submission-confirmation">
      <SuccessBanner
        title={t('medicalRequests.create.submit.confirmation.bannerTitle')}
        message={t('medicalRequests.create.submit.confirmation.bannerMessage')}
        headingLevel={3}
      />
      <RequestCard request={request} />
      <NextStepsTimeline timeline={request.timeline} />
    </div>
  )
}
