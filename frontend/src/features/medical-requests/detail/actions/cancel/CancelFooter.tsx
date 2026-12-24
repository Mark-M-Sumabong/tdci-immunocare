import { FilePenLine, Send } from 'lucide-react'
import { FormDialog } from '../../../../../components/FormDialog.tsx'
import { KeyValueList } from '../../../../../components/layout/KeyValueCard.tsx'
import { formatDate } from '../../../create/format.ts'
import { at } from '../actionText.ts'
import type { CancelState } from './useCancelRequest.ts'

/** Save as Draft and Submit Cancellation Request, with the confirmation that Submit opens. */
export function CancelFooter({ cancel }: { cancel: CancelState }) {
  const { busy, dirty, form, source, confirming } = cancel
  if (!form || !source) {
    return null
  }
  return (
    <>
      {cancel.error && !confirming ? (
        <p className="edit-form__error" role="alert">
          {cancel.error}
        </p>
      ) : null}
      <button type="button" className="button" onClick={cancel.saveDraft} disabled={!dirty || busy !== null} aria-busy={busy === 'draft' || undefined}>
        <FilePenLine size={16} aria-hidden="true" />
        {at(busy === 'draft' ? 'edit.footer.saving' : 'edit.footer.draft')}
      </button>
      <button
        type="button"
        className="button button--primary"
        onClick={cancel.review}
        disabled={busy !== null || source.preview.steps.length === 0}
        aria-busy={busy === 'check' || undefined}
      >
        <Send size={16} aria-hidden="true" />
        {at(busy === 'check' ? 'edit.footer.checking' : 'cancel.submit')}
      </button>
      {confirming ? (
        <FormDialog
          title={at('cancel.confirm.title')}
          description={<p>{at('cancel.confirm.text')}</p>}
          onSubmit={cancel.submit}
          onClose={cancel.cancelReview}
          submitLabel={at('cancel.submit')}
          busyLabel={at('edit.confirm.busy')}
          cancelLabel={at('edit.confirm.back')}
          busy={busy === 'submit'}
          error={cancel.error}
          tone="danger"
        >
          <KeyValueList
            rows={[
              { id: 'reason', label: at('cancel.details.reason'), value: source.reasons.find((reason) => reason.code === form.reasonCode)?.name ?? form.reasonCode },
              { id: 'date', label: at('cancel.details.date'), value: formatDate(form.effectiveDate) },
              { id: 'first', label: at('cancel.confirm.first'), value: confirming.steps[0]?.approverLabel },
            ]}
          />
        </FormDialog>
      ) : null}
    </>
  )
}
