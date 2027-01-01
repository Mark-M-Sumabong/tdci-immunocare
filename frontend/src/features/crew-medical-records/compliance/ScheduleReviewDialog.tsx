import { useId, useRef, useState } from 'react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { describeProblem } from '../../medical-requests/services/http.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import type { ReviewTasksService } from '../services/reviewTasks.ts'
import { EMPTY_REVIEW, readReviewForm, type ReviewErrors, type ReviewForm } from './complianceQuery.ts'
import { ct } from './complianceText.ts'
import { PeoplePicker } from './PeoplePicker.tsx'
import { MAX_NOTES, type ComplianceScope } from './types.ts'

type ScheduleReviewDialogProps = {
  scope: ComplianceScope
  /** The filters in words; null for everyone. */
  scopeText: string | null
  today: string
  service: Pick<ReviewTasksService, 'reviewers' | 'schedule'>
  onClose: () => void
  onScheduled: () => void
}

/** Plans a review of the report as it is filtered now (H3). Nothing runs on that day: the banner and the notices remind. */
export function ScheduleReviewDialog({ scope, scopeText, today, service, onClose, onScheduled }: ScheduleReviewDialogProps) {
  const id = useId()
  const people = useKept('reviewers', (signal) => service.reviewers(signal))
  const [form, setForm] = useState<ReviewForm>(EMPTY_REVIEW)
  const [errors, setErrors] = useState<ReviewErrors>({})
  const [problem, setProblem] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  // One key per attempt: sending the same answers again after no reply never plans it twice.
  const key = useRef<string | null>(null)

  const change = (patch: Partial<ReviewForm>) => {
    key.current = null
    setForm({ ...form, ...patch })
    setErrors({})
  }
  const submit = async () => {
    const read = readReviewForm(form, today)
    if ('errors' in read) {
      setErrors(read.errors)
      return
    }
    setBusy(true)
    setProblem(null)
    key.current ??= crypto.randomUUID()
    try {
      await service.schedule({ ...read.input, scope }, key.current)
      onScheduled()
    } catch (error) {
      setBusy(false)
      setProblem(describeProblem(error))
    }
  }
  const wrong = (field: keyof ReviewErrors) => (errors[field] ? ct(`review.errors.${field}`) : undefined)
  return (
    <FormDialog
      title={ct('review.title')}
      description={
        <>
          <p>{ct('review.intro')}</p>
          <p className="hub__strong">{ct('review.scope', { scope: scopeText ?? ct('review.everything') })}</p>
        </>
      }
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={ct('review.submit')}
      cancelLabel={ct('review.cancel')}
      busyLabel={ct('review.busy')}
      busy={busy}
      error={problem ?? people.error}
      submitDisabled={!people.value?.length}
    >
      <div className="field">
        <label className="field__label" htmlFor={`${id}-date`}>
          {ct('review.date')}
        </label>
        <input
          id={`${id}-date`}
          type="date"
          className="field__control"
          min={today}
          value={form.dueOn}
          disabled={busy}
          aria-invalid={errors.dueOn ? true : undefined}
          aria-describedby={errors.dueOn ? `${id}-date-error` : undefined}
          onChange={(event) => change({ dueOn: event.target.value })}
        />
        {errors.dueOn ? (
          <p id={`${id}-date-error`} className="field__error">
            {wrong('dueOn')}
          </p>
        ) : null}
      </div>
      {people.value ? (
        <PeoplePicker
          name="complianceReviewers"
          label={ct('review.reviewers')}
          people={people.value}
          empty={ct('review.nobody')}
          chosen={form.reviewers}
          error={wrong('reviewers')}
          disabled={busy}
          onChange={(reviewers) => change({ reviewers })}
        />
      ) : people.error ? null : (
        <p role="status">{ct('review.loading')}</p>
      )}
      <div className="field">
        <label className="field__label" htmlFor={`${id}-notes`}>
          {ct('review.notes')}
        </label>
        <textarea
          id={`${id}-notes`}
          className="field__control"
          rows={3}
          maxLength={MAX_NOTES}
          value={form.notes}
          disabled={busy}
          aria-describedby={`${id}-notes-hint`}
          onChange={(event) => change({ notes: event.target.value })}
        />
        <p id={`${id}-notes-hint`} className={errors.notes ? 'field__error' : 'field__hint'}>
          {wrong('notes') ?? ct('review.notesHint')}
        </p>
      </div>
    </FormDialog>
  )
}
