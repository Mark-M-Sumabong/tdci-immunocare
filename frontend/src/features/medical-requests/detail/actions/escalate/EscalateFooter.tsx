import { FilePenLine, Send } from 'lucide-react'
import { FormDialog } from '../../../../../components/FormDialog.tsx'
import { StatusBadge } from '../../../../../components/feedback/StatusBadge.tsx'
import { KeyValueList } from '../../../../../components/layout/KeyValueCard.tsx'
import { formatMoment } from '../../../create/format.ts'
import { at } from '../actionText.ts'
import { PRIORITY_TONES, levelName } from './escalationForm.ts'
import type { EscalateState } from './useEscalate.ts'

/** Save as Draft and Submit Escalation, with the confirmation that Submit opens. */
export function EscalateFooter({ escalate }: { escalate: EscalateState }) {
  const { busy, dirty, form, confirming } = escalate
  if (!form) {
    return null
  }
  const level = confirming?.levels.find((candidate) => candidate.level === form.level)
  return (
    <>
      {escalate.error && !confirming ? (
        <p className="edit-form__error" role="alert">
          {escalate.error}
        </p>
      ) : null}
      <button type="button" className="button" onClick={escalate.saveDraft} disabled={!dirty || busy !== null} aria-busy={busy === 'draft' || undefined}>
        <FilePenLine size={16} aria-hidden="true" />
        {at(busy === 'draft' ? 'edit.footer.saving' : 'edit.footer.draft')}
      </button>
      <button type="button" className="button button--primary" onClick={escalate.review} disabled={busy !== null} aria-busy={busy === 'check' || undefined}>
        <Send size={16} aria-hidden="true" />
        {at(busy === 'check' ? 'edit.footer.checking' : 'escalate.submit')}
      </button>
      {level ? (
        <FormDialog
          title={at('escalate.confirm.title')}
          description={<p>{at('escalate.confirm.text')}</p>}
          onSubmit={escalate.submit}
          onClose={escalate.cancelReview}
          submitLabel={at('escalate.submit')}
          busyLabel={at('edit.confirm.busy')}
          cancelLabel={at('edit.confirm.back')}
          busy={busy === 'submit'}
          error={escalate.error}
        >
          <KeyValueList
            rows={[
              { id: 'level', label: at('escalate.details.level'), value: levelName(level.level, level.recipient.label) },
              { id: 'priority', label: at('escalate.details.priority'), value: <StatusBadge label={at(`escalate.priorities.${form.priority}`)} tone={PRIORITY_TONES[form.priority]} /> },
              { id: 'cc', label: at('escalate.people.cc'), value: level.cc.map((copy) => copy.label).join(', ') },
              { id: 'due', label: at('escalate.people.due'), value: formatMoment(level.dueAt) },
            ]}
          />
        </FormDialog>
      ) : null}
    </>
  )
}
