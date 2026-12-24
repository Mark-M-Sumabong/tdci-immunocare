import { useState } from 'react'
import { FormDialog } from '../../../../../../components/FormDialog.tsx'
import { TextareaWithCounter } from '../../../../../../components/form/TextareaWithCounter.tsx'
import { ct } from '../communicationText.ts'
import { newIdempotencyKey } from '../services/shared.ts'
import { MESSAGE_MAX_LENGTH, type OutgoingKind } from '../types.ts'

/** Sends an update: null when it went through, else why not. */
export type SendOutgoing = (kind: OutgoingKind, body: string, key: string) => Promise<string | null>

type OutgoingDialogProps = {
  kind: OutgoingKind
  crewName: string | null
  /** The message to start from. */
  initialBody?: string
  onSend: SendOutgoing
  onClose: () => void
}

/** Writes one outgoing update and sends it; the key is kept while it is open, so a retry never sends it twice. */
export function OutgoingDialog({ kind, crewName, initialBody = '', onSend, onClose }: OutgoingDialogProps) {
  const [body, setBody] = useState(initialBody)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [touched, setTouched] = useState(false)
  const [key] = useState(newIdempotencyKey)

  const submit = async () => {
    setTouched(true)
    if (!body.trim()) return
    setBusy(true)
    setError(null)
    const problem = await onSend(kind, body, key)
    setBusy(false)
    if (problem) setError(problem)
    else onClose()
  }

  return (
    <FormDialog
      title={ct(`options.dialog.${kind}.title`)}
      description={`${ct(`options.dialog.${kind}.description`, { name: crewName ?? ct('people.contactKinds.CrewMember') })} ${ct('options.dialog.queued')}`}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={ct('options.dialog.send')}
      cancelLabel={ct('options.dialog.cancel')}
      busy={busy}
      busyLabel={ct('options.dialog.sending')}
      error={error}
    >
      <TextareaWithCounter
        label={ct('options.dialog.message')}
        value={body}
        onChange={setBody}
        maxLength={MESSAGE_MAX_LENGTH}
        rows={5}
        required
        error={touched && !body.trim() ? ct('options.dialog.bodyRequired') : undefined}
      />
    </FormDialog>
  )
}
