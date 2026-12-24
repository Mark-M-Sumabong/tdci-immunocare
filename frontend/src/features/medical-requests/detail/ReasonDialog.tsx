import { useRef, useState, type ReactNode } from 'react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { PillRadioGroup } from '../../../components/form/PillRadioGroup.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../components/form/TextareaWithCounter.tsx'
import type { ReviewDone } from '../types/requestDetail.ts'
import { docText } from './documentReviewText.ts'
import { classifyReviewProblem, type ReviewProblemOutcome } from './reviewProblems.ts'

/** The note's, rejection text's and reason's limit, as the API checks it (section 14.3). */
export const REVIEW_TEXT_MAX = 500

/** One choice; `requiresText` makes the text required when it is chosen (e.g. the rejection reason "Other"). */
export type ReasonChoice = { value: string; label: string; requiresText?: boolean }

type ReasonDialogProps<Result> = {
  title: string
  description?: ReactNode
  submitLabel: string
  busyLabel: string
  tone?: 'primary' | 'danger'
  /**
   * A required choice: a drop-down (rejection reasons) or pills (Applies / Doesn't apply). `field` is the API's field
   * key, so its 400 error shows on the control.
   */
  choice?: { kind: 'select' | 'pills'; label: string; field: string; options: readonly ReasonChoice[]; placeholder?: string }
  /**
   * The text area. `required` makes it always required; otherwise only a chosen option's `requiresText` does.
   * `missing` is what a required one says when it is empty; by default it asks for a reason.
   */
  text: { label: string; field: string; required?: boolean; missing?: string }
  /**
   * Sends the command. `idempotencyKey` is a UUID per attempt, reused when the last attempt got no answer, so a retry
   * never acts twice. `text` is null when left empty.
   */
  submit: (values: { choice: string | null; text: string | null }, idempotencyKey: string) => Promise<Result>
  onClose: () => void
  onDone: (result: Result) => void
  /** The document or requirement changed, or the request moved on: the tab reloads; the dialog stays open with a message. */
  onChanged: () => void
  /** What a refusal means here; the document review endpoints' answers unless given. */
  classify?: (error: unknown, fields: readonly string[]) => ReviewProblemOutcome
}

/**
 * The dialog behind Verify (optional note), Reject (reason and text) and Set Applicability (applies or not, and a
 * reason): an optional required choice and a text area, checked here as the API checks them, then sent once per
 * attempt. Deciding a change request's step uses it too, with its own `classify`. The text is seen by everyone who can open the request, so the field warns against medical details.
 */
export function ReasonDialog<Result = ReviewDone>({
  title,
  description,
  submitLabel,
  busyLabel,
  tone,
  choice,
  text,
  submit,
  onClose,
  onDone,
  onChanged,
  classify = classifyReviewProblem,
}: ReasonDialogProps<Result>) {
  const [chosen, setChosen] = useState<string | null>(null)
  const [value, setValue] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)

  const textRequired = text.required === true || (choice?.options.find((option) => option.value === chosen)?.requiresText ?? false)
  const clearField = (field: string) =>
    setFieldErrors((current) => {
      if (!(field in current)) {
        return current
      }
      const next = { ...current }
      delete next[field]
      return next
    })

  const send = async () => {
    if (running.current) {
      return
    }
    const trimmed = value.trim()
    const missing: Record<string, string> = {}
    if (choice && chosen === null) {
      missing[choice.field] = docText('reasonDialog.choiceRequired')
    }
    if (textRequired && trimmed === '') {
      missing[text.field] = text.missing ?? docText('reasonDialog.textRequired')
    }
    if (Object.keys(missing).length > 0) {
      setFieldErrors(missing)
      return
    }
    running.current = true
    const key = pendingKey.current ?? crypto.randomUUID()
    pendingKey.current = key
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      const result = await submit({ choice: chosen, text: trimmed === '' ? null : trimmed }, key)
      pendingKey.current = null
      onDone(result)
    } catch (problem: unknown) {
      const outcome = classify(problem, choice ? [choice.field, text.field] : [text.field])
      if (!outcome.keepKey) {
        pendingKey.current = null
      }
      setError(outcome.message)
      setFieldErrors(outcome.fieldErrors)
      if (outcome.changed) {
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  const choose = (next: string) => {
    setChosen(next)
    if (choice) {
      clearField(choice.field)
    }
  }
  const choiceError = choice ? fieldErrors[choice.field] : undefined
  return (
    <FormDialog
      title={title}
      description={description}
      onSubmit={() => void send()}
      onClose={onClose}
      submitLabel={submitLabel}
      busyLabel={busyLabel}
      cancelLabel={docText('reasonDialog.cancel')}
      busy={busy}
      error={error}
      tone={tone}
    >
      {choice?.kind === 'select' ? (
        <SelectField
          label={choice.label}
          name={choice.field}
          options={choice.options}
          value={chosen ?? ''}
          onChange={(next) => (next === '' ? setChosen(null) : choose(next))}
          placeholder={choice.placeholder}
          required
          requiredText={docText('reasonDialog.required')}
          error={choiceError}
          disabled={busy}
        />
      ) : null}
      {choice?.kind === 'pills' ? (
        <PillRadioGroup
          name={choice.field}
          label={choice.label}
          options={choice.options}
          value={chosen}
          onChange={choose}
          required
          requiredText={docText('reasonDialog.required')}
          error={choiceError}
          disabled={busy}
        />
      ) : null}
      <TextareaWithCounter
        label={text.label}
        name={text.field}
        value={value}
        onChange={(next) => {
          setValue(next)
          clearField(text.field)
        }}
        maxLength={REVIEW_TEXT_MAX}
        required={textRequired}
        requiredText={docText('reasonDialog.required')}
        hint={docText('reasonDialog.warning')}
        error={fieldErrors[text.field]}
        disabled={busy}
        formatCount={(used, max) => docText('reasonDialog.count', { used, max })}
        formatRemaining={(left) => docText('reasonDialog.remaining', { count: left })}
      />
    </FormDialog>
  )
}
