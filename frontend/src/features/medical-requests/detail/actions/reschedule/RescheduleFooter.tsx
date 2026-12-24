import { FilePenLine, Send } from 'lucide-react'
import { FormDialog } from '../../../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { at, impactText } from '../actionText.ts'
import { slotText } from './rescheduleForm.ts'
import type { RescheduleState } from './useReschedule.ts'

/** Save as Draft and Submit Reschedule Request, with the Reschedule Confirmation that Submit opens. */
export function RescheduleFooter({ reschedule }: { reschedule: RescheduleState }) {
  const { busy, dirty, confirming } = reschedule
  if (!reschedule.form) {
    return null
  }
  const warnings = confirming?.checks.filter((check) => check.status === 'warn') ?? []
  return (
    <>
      {reschedule.error && !confirming ? (
        <p className="edit-form__error" role="alert">
          {reschedule.error}
        </p>
      ) : null}
      <button type="button" className="button" onClick={reschedule.saveDraft} disabled={!dirty || busy !== null} aria-busy={busy === 'draft' || undefined}>
        <FilePenLine size={16} aria-hidden="true" />
        {at(busy === 'draft' ? 'edit.footer.saving' : 'edit.footer.draft')}
      </button>
      <button type="button" className="button button--primary" onClick={reschedule.review} disabled={busy !== null} aria-busy={busy === 'check' || undefined}>
        <Send size={16} aria-hidden="true" />
        {at(busy === 'check' ? 'edit.footer.checking' : 'reschedule.submit')}
      </button>
      {confirming ? (
        <FormDialog
          title={at('reschedule.confirm.title')}
          description={
            <p>
              {at('reschedule.confirm.question', {
                slot: slotText(confirming.new.appointmentDate, confirming.new.appointmentStartTime),
                clinic: confirming.new.clinicName ?? at('none'),
              })}
            </p>
          }
          onSubmit={reschedule.submit}
          onClose={reschedule.cancelReview}
          submitLabel={at('reschedule.submit')}
          busyLabel={at('edit.confirm.busy')}
          cancelLabel={at('edit.confirm.back')}
          busy={busy === 'submit'}
          error={reschedule.error}
        >
          <InfoCallout title={at('edit.confirm.approvalTitle')}>
            <p>{at('reschedule.notHeld')}</p>
          </InfoCallout>
          {confirming.needsReconfirmation || warnings.length > 0 ? (
            <InfoCallout tone="warning" title={at('reschedule.confirm.warnings')}>
              <ul className="reschedule-form__warnings">
                {confirming.needsReconfirmation ? <li>{at('reschedule.reconfirm.text')}</li> : null}
                {warnings
                  // Said above, more fully.
                  .filter((check) => !(confirming.needsReconfirmation && check.key === 'clinic-change'))
                  .map((check) => (
                    <li key={check.key}>{impactText(check)}</li>
                  ))}
              </ul>
            </InfoCallout>
          ) : null}
        </FormDialog>
      ) : null}
    </>
  )
}
