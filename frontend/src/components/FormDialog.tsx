import { useId, type FormEvent, type ReactNode } from 'react'
import { CircleAlert, LoaderCircle } from 'lucide-react'
import { Dialog } from './Dialog.tsx'
import './FormDialog.css'

type FormDialogProps = {
  title: string
  /** Optional text under the title, before the fields. */
  description?: ReactNode
  /** The fields. Field errors are shown by the fields themselves. */
  children: ReactNode
  /** Called on the submit button or Enter in a single-line field. The dialog doesn't validate: the caller does. */
  onSubmit: () => void
  onClose: () => void
  submitLabel: string
  cancelLabel: string
  /** Read by screen readers on the submit button while busy, e.g. "Approving…". Defaults to the submit label. */
  busyLabel?: string
  /** A request is running: both buttons are disabled and Escape doesn't close, so the outcome is never left unknown. */
  busy?: boolean
  /** A message about the whole form (not one field), e.g. "This request was changed. Reload it and try again." */
  error?: string | null
  /** `danger` for a destructive or final decision, e.g. Reject. */
  tone?: 'primary' | 'danger'
  size?: 'default' | 'wide'
  /** Blocks the submit button, e.g. until a ChecklistGate is met. Use `submitDescribedBy` to say why. */
  submitDisabled?: boolean
  /** The id of the text that explains a blocked submit button (e.g. a ChecklistGate's summary). */
  submitDescribedBy?: string
}

/**
 * A dialog holding a form (e.g. Approve or Reject): the standard Dialog (focus kept inside, Escape closes, the page
 * hidden from screen readers) around a real form, so the submit button and Enter submit it. Every text comes from the
 * caller (translated). Render it to open it; unmount it to close it.
 */
export function FormDialog({
  title,
  description,
  children,
  onSubmit,
  onClose,
  submitLabel,
  cancelLabel,
  busyLabel,
  busy = false,
  error,
  tone = 'primary',
  size,
  submitDisabled = false,
  submitDescribedBy,
}: FormDialogProps) {
  const formId = useId()

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!busy && !submitDisabled) {
      onSubmit()
    }
  }

  return (
    <Dialog
      title={title}
      size={size}
      onClose={() => {
        if (!busy) {
          onClose()
        }
      }}
      actions={
        <>
          <button type="button" className="button" onClick={onClose} disabled={busy}>
            {cancelLabel}
          </button>
          <button
            type="submit"
            form={formId}
            className={`button ${tone === 'danger' ? 'button--danger' : 'button--primary'}`}
            disabled={busy || submitDisabled}
            aria-busy={busy || undefined}
            aria-describedby={submitDescribedBy}
          >
            {busy ? <LoaderCircle className="form-dialog__spinner" size={16} aria-hidden="true" /> : null}
            {busy ? <span aria-hidden="true">{submitLabel}</span> : submitLabel}
            {busy ? <span className="visually-hidden">{busyLabel ?? submitLabel}</span> : null}
          </button>
        </>
      }
    >
      <form id={formId} className="form-dialog" onSubmit={submit} noValidate aria-busy={busy || undefined}>
        {description ? <div className="form-dialog__description">{description}</div> : null}
        {error ? (
          <div className="form-dialog__error" role="alert">
            <CircleAlert size={16} aria-hidden="true" />
            <span>{error}</span>
          </div>
        ) : null}
        {children}
      </form>
    </Dialog>
  )
}
