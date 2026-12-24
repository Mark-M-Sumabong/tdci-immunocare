import { FilePenLine, RotateCcw, Send } from 'lucide-react'
import { FormDialog } from '../../../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { ChangesTable } from '../ChangesTable.tsx'
import { at } from '../actionText.ts'
import { previewChanges } from './editForm.ts'
import type { EditRequestState } from './useEditRequest.ts'

/** Reset Changes, Save as Draft and Update Request, with the confirmation Update Request opens. */
export function EditFooter({ edit }: { edit: EditRequestState }) {
  const { busy, dirty, changed, confirming } = edit
  if (!edit.form) {
    return null
  }
  const material = (confirming?.fields ?? []).filter((field) => field.rule === 'Material' && field.after).map((field) => field.field)
  return (
    <div className="request-detail__footer-actions">
      {edit.error && !confirming ? (
        <p className="edit-form__error" role="alert">
          {edit.error}
        </p>
      ) : null}
      <button type="button" className="button" onClick={edit.reset} disabled={!dirty || busy !== null}>
        <RotateCcw size={16} aria-hidden="true" />
        {at('edit.footer.reset')}
      </button>
      <button type="button" className="button" onClick={edit.saveDraft} disabled={!dirty || busy !== null} aria-busy={busy === 'draft' || undefined}>
        <FilePenLine size={16} aria-hidden="true" />
        {at(busy === 'draft' ? 'edit.footer.saving' : 'edit.footer.draft')}
      </button>
      <button
        type="button"
        className="button button--primary"
        onClick={edit.review}
        disabled={changed.length === 0 || busy !== null}
        aria-busy={busy === 'check' || undefined}
      >
        <Send size={16} aria-hidden="true" />
        {at(busy === 'check' ? 'edit.footer.checking' : 'edit.footer.update')}
      </button>
      {confirming ? (
        <FormDialog
          title={at('edit.confirm.title')}
          onSubmit={edit.submit}
          onClose={edit.cancelReview}
          submitLabel={at(confirming.needsApproval ? 'edit.confirm.send' : 'edit.confirm.apply')}
          busyLabel={at('edit.confirm.busy')}
          cancelLabel={at('edit.confirm.back')}
          busy={busy === 'submit'}
          error={edit.error}
          size="wide"
        >
          <InfoCallout tone={confirming.needsApproval ? 'warning' : 'info'} title={at(confirming.needsApproval ? 'edit.confirm.approvalTitle' : 'edit.confirm.nowTitle')}>
            <p>{at(confirming.needsApproval ? 'edit.confirm.approvalText' : 'edit.confirm.nowText')}</p>
          </InfoCallout>
          <ChangesTable changes={previewChanges(confirming.fields)} caption={at('edit.confirm.caption')} material={material} />
        </FormDialog>
      ) : null}
    </div>
  )
}
