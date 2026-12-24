import { useState } from 'react'
import { MessageSquareShare } from 'lucide-react'
import { OutgoingDialog } from '../tabs/communication/side/OutgoingDialog.tsx'
import { problemText } from '../tabs/communication/communicationText.ts'
import { apiOutgoingUpdatesService, type OutgoingUpdatesService } from '../tabs/communication/services/outgoingUpdatesService.ts'
import { at } from './actionText.ts'

type NotifyCrewButtonProps = {
  requestId: number
  crewName: string
  /** The message to start from; the sender edits it. */
  message: string
  onSent: () => void
  service?: OutgoingUpdatesService
}

/** Notify Crew: the Communication tab's crew update, posted to the crew thread and queued. Nothing is sent before Send. */
export function NotifyCrewButton({ requestId, crewName, message, onSent, service = apiOutgoingUpdatesService }: NotifyCrewButtonProps) {
  const [open, setOpen] = useState(false)
  return (
    <>
      <button type="button" className="button" onClick={() => setOpen(true)}>
        <MessageSquareShare size={16} aria-hidden="true" />
        {at('notifyCrew.button')}
      </button>
      {open ? (
        <OutgoingDialog
          kind="crew"
          crewName={crewName}
          initialBody={message}
          onSend={async (kind, body, key) => {
            try {
              await service.send(requestId, kind, body, key)
              onSent()
              return null
            } catch (problem: unknown) {
              return problemText(problem)
            }
          }}
          onClose={() => setOpen(false)}
        />
      ) : null}
    </>
  )
}
