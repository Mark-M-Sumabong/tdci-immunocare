import { useState } from 'react'
import { Megaphone, Send, UserCheck } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { FormDialog } from '../../../../../../components/FormDialog.tsx'
import { TextareaWithCounter } from '../../../../../../components/form/TextareaWithCounter.tsx'
import { ct } from '../communicationText.ts'
import { newIdempotencyKey } from '../services/shared.ts'
import { MESSAGE_MAX_LENGTH, type OutgoingKind } from '../types.ts'

type CommunicationOptionsProps = {
  /** SendExternalUpdate: the crew update and the approver notice. */
  canSendExternal: boolean
  /** PostMessage: the team broadcast. */
  canBroadcast: boolean
  /** B8: no outgoing updates on a closed request. */
  closed: boolean
  crewName: string | null
  onSend: (kind: OutgoingKind, body: string, key: string) => Promise<string | null>
}

const ICONS = { crew: Send, approver: UserCheck, broadcast: Megaphone } as const

/**
 * Send Update to Crew, Notify Approver and Broadcast to Team (B6). Each posts in its thread and queues the email
 * (shown as Queued: the email delivery of Module 10 isn't built). Unavailable on a closed request.
 */
export function CommunicationOptions({ canSendExternal, canBroadcast, closed, crewName, onSend }: CommunicationOptionsProps) {
  const [open, setOpen] = useState<OutgoingKind | null>(null)
  const kinds: OutgoingKind[] = [...(canSendExternal ? (['crew', 'approver'] as const) : []), ...(canBroadcast ? (['broadcast'] as const) : [])]
  if (kinds.length === 0) {
    return null
  }
  return (
    <Panel title={ct('options.title')} className="comm-panel print-hidden">
      <div className="comm-options">
        {kinds.map((kind) => {
          const Icon = ICONS[kind]
          return (
            <button key={kind} type="button" className="button comm-option" disabled={closed} onClick={() => setOpen(kind)} title={closed ? ct('options.closedHint') : undefined}>
              <Icon size={16} aria-hidden="true" />
              {ct(`options.${kind}`)}
            </button>
          )
        })}
        {closed ? <p className="comm-hint">{ct('options.closedHint')}</p> : null}
      </div>
      {open ? <OutgoingDialog kind={open} crewName={crewName} onSend={onSend} onClose={() => setOpen(null)} /> : null}
    </Panel>
  )
}

function OutgoingDialog({ kind, crewName, onSend, onClose }: { kind: OutgoingKind; crewName: string | null; onSend: CommunicationOptionsProps['onSend']; onClose: () => void }) {
  const [body, setBody] = useState('')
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
