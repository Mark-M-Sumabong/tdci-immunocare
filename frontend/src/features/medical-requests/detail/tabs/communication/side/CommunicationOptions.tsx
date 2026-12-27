import { useState } from 'react'
import { Megaphone, Send, UserCheck } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { ct } from '../communicationText.ts'
import type { OutgoingKind } from '../types.ts'
import { OutgoingDialog, type SendOutgoing } from './OutgoingDialog.tsx'

type CommunicationOptionsProps = {
  /** SendExternalUpdate, which the server needs for all three (B8). */
  canSendExternal: boolean
  /** B8: no outgoing updates on a closed request. */
  closed: boolean
  crewName: string | null
  onSend: SendOutgoing
}

const KINDS: readonly OutgoingKind[] = ['crew', 'approver', 'broadcast']

const ICONS = { crew: Send, approver: UserCheck, broadcast: Megaphone } as const

/**
 * Send Update to Crew, Notify Approver and Broadcast to Team (B6). Each posts in its thread. Approvers and
 * the team are notified in the app; an update to crew stays Queued, because nothing can reach crew yet. Unavailable on a closed request.
 */
export function CommunicationOptions({ canSendExternal, closed, crewName, onSend }: CommunicationOptionsProps) {
  const [open, setOpen] = useState<OutgoingKind | null>(null)
  if (!canSendExternal) {
    return null
  }
  return (
    <Panel title={ct('options.title')} className="comm-panel print-hidden">
      <div className="comm-options">
        {KINDS.map((kind) => {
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
