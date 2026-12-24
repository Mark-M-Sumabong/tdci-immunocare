import { useRef, useState } from 'react'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import { classifyActionProblem } from './actionProblems.ts'
import { at } from './actionText.ts'

type ConfirmCommandDialogProps = {
  /** Under `medicalRequests.actions.*`: `title`, `text`, `submit`, `busy` and `cancel`. */
  texts: string
  tone?: 'primary' | 'danger'
  /** The key is a UUID, kept when the last attempt got no answer, so trying again never acts twice. */
  send: (idempotencyKey: string) => Promise<unknown>
  onClose: () => void
  onDone: () => void
  /** Someone else changed it meanwhile: the page loads again; the dialog stays open with a message. */
  onChanged: () => void
}

/** A command that needs no input, only a yes: withdrawing, or acknowledging an escalation. */
export function ConfirmCommandDialog({ texts, tone, send, onClose, onDone, onChanged }: ConfirmCommandDialogProps) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const running = useRef(false)
  const key = useRef<string | null>(null)

  const submit = async () => {
    if (running.current) {
      return
    }
    running.current = true
    key.current ??= crypto.randomUUID()
    setBusy(true)
    setError(null)
    try {
      await send(key.current)
      onDone()
    } catch (problem: unknown) {
      const outcome = classifyActionProblem(problem, [])
      if (!outcome.keepKey) {
        key.current = null
      }
      setError(outcome.message)
      if (outcome.changed) {
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  return (
    <FormDialog
      title={at(`${texts}.title`)}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={at(`${texts}.submit`)}
      busyLabel={at(`${texts}.busy`)}
      cancelLabel={at(`${texts}.cancel`)}
      busy={busy}
      error={error}
      tone={tone}
    >
      <p>{at(`${texts}.text`)}</p>
    </FormDialog>
  )
}
