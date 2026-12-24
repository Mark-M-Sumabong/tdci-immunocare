import { useState } from 'react'
import { Megaphone, Send, UserCheck } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { ct } from '../communicationText.ts'
import type { OutgoingKind } from '../types.ts'
import { OutgoingDialog, type SendOutgoing } from './OutgoingDialog.tsx'

type CommunicationOptionsProps = {
  /** SendExternalUpdate: the crew update and the approver notice. */
  canSendExternal: boolean
  /** PostMessage: the team broadcast. */
  canBroadcast: boolean
  /** B8: no outgoing updates on a closed request. */
  closed: boolean
  crewName: string | null
  onSend: SendOutgoing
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
