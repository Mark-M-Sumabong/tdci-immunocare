import { useEffect, useId, useRef } from 'react'
import { CircleAlert, ExternalLink, RotateCcw } from 'lucide-react'
import { t } from '../../../../../i18n/i18n.ts'
import { appPaths, navigate } from '../../../../../routes/appRoute.ts'
import type { OpenRequests } from '../../../types/medicalRequest.ts'
import { statusLabel } from '../../../statusConfig.ts'
import { formatDate, formatTime } from '../../format.ts'
import { failedRuleText, READINESS_STEP_IDS } from '../../readinessText.ts'
import { useMedicalRequestForm } from '../../wizard/MedicalRequestFormContext.ts'
import type { SubmitProblem } from '../../wizard/useSubmissionData.ts'
import { ReviewGroup, ReviewSummary } from '../ReviewAttachStep/ReviewSummary.tsx'
import '../ReviewAttachStep/ReviewAttachStep.css'
import './SubmitStep.css'

type PreSubmitReviewProps = {
  goToStep: (stepId: string) => void
  /** False when the role can't submit: the checkbox and the button are replaced by an explanation. */
  canSubmit: boolean
}

/**
 * Step 5 before submitting (section 14.2, state 1): the saved request read-only with Edit links, the included documents
 * and remarks, why the last attempt didn't go through, and the attestation. Submit Request itself is the wizard
 * footer's primary button, enabled when readiness passes (the rail's Submission Readiness) and the box is checked.
 */
export function PreSubmitReview({ goToStep, canSubmit }: PreSubmitReviewProps) {
  const form = useMedicalRequestForm()
  const { reviewAttach, submission, values, draft } = form
  const { open } = reviewAttach
  const reviewHeadingId = useId()
  const attestationId = useId()
  const hintId = useId()

  // The files and readiness, if Step 5 is the first step shown with them (e.g. after a reload).
  useEffect(() => open(), [open])

  const included = reviewAttach.attachments.filter((attachment) => attachment.includeInRequest)
  const busy = submission.submitting

  return (
    <div className="review-attach submit-step">
      <section className="review-attach__section" aria-labelledby={reviewHeadingId}>
        <h3 id={reviewHeadingId} className="review-attach__heading">
          {t('medicalRequests.create.submit.reviewTitle')}
        </h3>
        <ReviewSummary goToStep={goToStep} disabled={busy} />
        <ReviewGroup
          title={t('medicalRequests.create.submit.documentsTitle')}
          rows={[
            {
              label: t('medicalRequests.create.submit.documents'),
              value:
                included.length > 0
                  ? included.map((attachment) => `${attachment.documentType.name}: ${attachment.fileName}`).join('; ')
                  : t('medicalRequests.create.submit.noDocuments'),
            },
            { label: t('medicalRequests.create.submit.remarks'), value: values.remarks.trim() || t('medicalRequests.create.submit.noRemarks') },
          ]}
          onEdit={() => goToStep(READINESS_STEP_IDS.reviewAttach)}
          disabled={busy}
        />
        {reviewAttach.attachmentsError ? <p className="review-attach__problem">{reviewAttach.attachmentsError}</p> : null}
      </section>

      {submission.problem && submission.problem.kind !== 'stale-version' && submission.problem.kind !== 'duplicate' ? (
        <SubmitProblemNotice
          problem={submission.problem}
          goToStep={goToStep}
          onChooseAnotherTime={() => {
            // The time is cleared, so Step 3 asks for a new one (and Next saves it before coming back). The clinic's
            // cached days and times are dropped, so the taken time shows as full instead of still available.
            if (values.clinic) {
              form.clinicSchedule.refresh(values.clinic.id)
            }
            form.setValue('appointmentStartTime', '')
            submission.dismissProblem()
            goToStep(READINESS_STEP_IDS.clinicSchedule)
          }}
          onRetry={() => void submission.submit().then((result) => result && navigate(appPaths.submitted(result.id), { replace: true }))}
          onOpenSubmitted={draft ? () => navigate(appPaths.submitted(draft.id), { replace: true }) : undefined}
        />
      ) : null}

      {submission.duplicates ? (
        <DuplicateNotice
          open={submission.duplicates}
          reason={submission.duplicateReason}
          onReason={submission.setDuplicateReason}
          reasonMissing={submission.duplicateReasonMissing}
          disabled={busy}
        />
      ) : null}

      <section className="review-attach__section submit-step__attestation" aria-labelledby={attestationId}>
        {canSubmit ? (
          <>
            <label className="submit-step__check" id={attestationId}>
              <input
                type="checkbox"
                checked={submission.attested}
                onChange={(event) => submission.setAttested(event.target.checked)}
                disabled={busy || draft === null}
                aria-describedby={hintId}
                required
              />
              <span>{t('medicalRequests.create.submit.attestation')}</span>
            </label>
            <p id={hintId} className="review-attach__note">
              {t('medicalRequests.create.submit.howToSubmit')}
            </p>
          </>
        ) : (
          <p id={attestationId} className="submit-step__not-allowed" role="note">
            <CircleAlert size={16} aria-hidden="true" />
            {t('medicalRequests.create.submit.notAllowed')}
          </p>
        )}
      </section>
    </div>
  )
}

const REASON_MAX_LENGTH = 500

type DuplicateNoticeProps = {
  open: OpenRequests
  reason: string
  onReason: (reason: string) => void
  reasonMissing: boolean
  disabled: boolean
}

/** The duplicate warning (section 14.24): what is open already, and why this request is needed too. */
export function DuplicateNotice({ open, reason, onReason, reasonMissing, disabled }: DuplicateNoticeProps) {
  const text = (key: string, options?: Record<string, unknown>) => t(`medicalRequests.create.submit.duplicate.${key}`, options)
  const reasonId = useId()
  const hintId = useId()
  const errorId = useId()
  const field = useRef<HTMLTextAreaElement>(null)

  useEffect(() => {
    if (reasonMissing) field.current?.focus()
  }, [reasonMissing])

  return (
    <div className="create-request__problem submit-step__problem">
      <CircleAlert size={18} aria-hidden="true" />
      <div className="submit-step__problem-body">
        <div role="alert">
          <p>
            <strong>{text('title')}</strong>
          </p>
          <p>{text('text')}</p>
        </div>
        <ul className="submit-step__failed">
          {open.requests.map((request) => (
            <li key={request.id}>
              <a href={appPaths.request(request.id)} target="_blank" rel="noopener">
                {request.requestNumber}
                <span className="visually-hidden"> ({text('newTab')})</span>
              </a>
              {`: ${statusLabel(request.status)}`}
              {request.clinicName && request.appointmentDate && request.appointmentStartTime
                ? `. ${text('appointment', {
                    clinic: request.clinicName,
                    date: formatDate(request.appointmentDate),
                    time: formatTime(request.appointmentStartTime.slice(0, 5)),
                  })}`
                : null}
            </li>
          ))}
          {open.hidden > 0 ? <li>{text('hidden', { count: open.hidden })}</li> : null}
        </ul>
        <div className="submit-step__reason">
          <label htmlFor={reasonId}>{text('reason')}</label>
          <textarea
            ref={field}
            id={reasonId}
            rows={3}
            maxLength={REASON_MAX_LENGTH}
            value={reason}
            onChange={(event) => onReason(event.target.value)}
            disabled={disabled}
            required
            aria-invalid={reasonMissing}
            aria-describedby={reasonMissing ? `${errorId} ${hintId}` : hintId}
          />
          {reasonMissing ? (
            <p id={errorId} className="review-attach__problem">
              {text('reasonMissing')}
            </p>
          ) : null}
          <p id={hintId} className="review-attach__note">
            {text('reasonHint')}
          </p>
        </div>
      </div>
    </div>
  )
}

type SubmitProblemNoticeProps = {
  problem: Exclude<SubmitProblem, { kind: 'stale-version' | 'duplicate' }>
  goToStep: (stepId: string) => void
  onChooseAnotherTime: () => void
  onRetry: () => void
  onOpenSubmitted?: () => void
}

/** Why the last submission didn't go through, with the way out of each case (section 14.15). */
function SubmitProblemNotice({ problem, goToStep, onChooseAnotherTime, onRetry, onOpenSubmitted }: SubmitProblemNoticeProps) {
  const text = (key: string, options?: Record<string, string>) => t(`medicalRequests.create.submit.problems.${key}`, options)
  return (
    <div className="create-request__problem submit-step__problem" role="alert">
      <CircleAlert size={18} aria-hidden="true" />
      <div className="submit-step__problem-body">
        {problem.kind === 'not-ready' ? (
          <>
            <p>{text('notReady')}</p>
            <ul className="submit-step__failed">
              {problem.rules.map((rule) => (
                <li key={rule.key}>
                  <span>{failedRuleText(rule)}</span>{' '}
                  <button type="button" className="review-attach__link" onClick={() => goToStep(READINESS_STEP_IDS[rule.step])}>
                    {t('medicalRequests.create.reviewAttach.review.edit')}
                  </button>
                </li>
              ))}
            </ul>
          </>
        ) : problem.kind === 'slot-taken' ? (
          <>
            <p>{text('slotTaken')}</p>
            <button type="button" className="button button--small" onClick={onChooseAnotherTime}>
              {text('chooseAnotherTime')}
            </button>
          </>
        ) : problem.kind === 'not-a-draft' ? (
          <>
            <p>{text('alreadySubmitted')}</p>
            {onOpenSubmitted ? (
              <button type="button" className="button button--small" onClick={onOpenSubmitted}>
                <ExternalLink size={14} aria-hidden="true" />
                {text('openSubmitted')}
              </button>
            ) : null}
          </>
        ) : problem.kind === 'network' ? (
          <>
            <p>{text('network', { message: problem.message })}</p>
            <button type="button" className="button button--small" onClick={onRetry}>
              <RotateCcw size={14} aria-hidden="true" />
              {text('retry')}
            </button>
          </>
        ) : problem.kind === 'forbidden' ? (
          <p>{text('forbidden')}</p>
        ) : (
          <p>{text('failed', { message: problem.message })}</p>
        )}
      </div>
    </div>
  )
}
