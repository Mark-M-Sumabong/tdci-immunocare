import { useId, useState } from 'react'
import { hasPermission, Permission } from '../../../../auth/permissions.ts'
import { useSession } from '../../../../auth/sessionContext.ts'
import { RichTextComposer } from '../../../../components/communication/RichTextComposer.tsx'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import { formatMoment } from '../../create/format.ts'
import { composerTexts } from '../../detail/tabs/communication/communicationText.ts'
import { useMessageFiles } from '../../detail/tabs/communication/messages/useMessageFiles.tsx'
import { useMessageFileViewer } from '../../detail/tabs/communication/messages/useMessageFileViewer.tsx'
import { MESSAGE_MAX_LENGTH } from '../../detail/tabs/communication/types.ts'
import type { ClarificationServices } from '../services/index.ts'
import type { ClarificationRound, ClarificationSaved } from '../types.ts'
import { ClarificationConversation } from './ClarificationConversation.tsx'
import { clt, nameOr } from './clarificationText.ts'
import './clarifications.css'
import { useClarificationCommand } from './useClarificationCommand.ts'
import { useThreadMessages } from './useThreadMessages.ts'

type RespondToClarificationDialogProps = {
  requestId: number
  requestNumber: string
  round: Pick<ClarificationRound, 'id' | 'version' | 'requestedByName' | 'dueAt' | 'time' | 'threadId'>
  services: ClarificationServices
  onClose: () => void
  onAnswered: (saved: ClarificationSaved) => void
  /** It was answered, withdrawn or decided meanwhile. */
  onChanged: () => void
}

/**
 * Submit Response: the question, and the answer under it. The first submitted answer returns the request to its
 * approvers. A revision alone is an answer too; the server knows whether there is one.
 */
export function RespondToClarificationDialog({ requestId, requestNumber, round, services, onClose, onAnswered, onChanged }: RespondToClarificationDialogProps) {
  const canAttach = hasPermission(useSession().user.permissions, Permission.MedicalRequestsPostMessage)
  const [message, setMessage] = useState('')
  const [missing, setMissing] = useState<string | null>(null)
  const hintId = useId()
  const thread = useThreadMessages(round.threadId, 0, services.messages)
  const viewer = useMessageFileViewer(requestId, services.files)
  const { files, uploading, attachment } = useMessageFiles(requestId, services.files, false)
  const { busy, problem, clear, run } = useClarificationCommand(['message', 'attachmentIds'], onChanged)

  const submit = () => {
    const text = message.trim()
    if (!text && files.length > 0) {
      setMissing(clt('respond.missing'))
      return
    }
    void run(
      'respond',
      (key) => services.clarifications.respond(requestId, round.id, { version: round.version, message: text || null, attachmentIds: files.map((file) => file.id) }, key),
      onAnswered,
    )
  }

  return (
    <FormDialog
      title={clt('respond.title')}
      description={
        <p>{clt(round.time?.overdue ? 'respond.introLate' : 'respond.intro', { name: nameOr(round.requestedByName), number: requestNumber, time: formatMoment(round.dueAt) })}</p>
      }
      onSubmit={submit}
      onClose={onClose}
      submitLabel={clt('respond.submit')}
      busyLabel={clt('respond.busy')}
      cancelLabel={clt('respond.cancel')}
      busy={busy !== null}
      error={problem?.message}
      submitDisabled={uploading}
      submitDescribedBy={hintId}
      size="wide"
    >
      <ClarificationConversation thread={thread} viewer={viewer} awaiting={null} />
      <RichTextComposer
        label={clt('respond.message')}
        value={message}
        onChange={(value) => {
          setMessage(value)
          setMissing(null)
          clear()
        }}
        onSubmit={submit}
        maxLength={MESSAGE_MAX_LENGTH}
        texts={composerTexts()}
        placeholder={clt('respond.placeholder')}
        disabled={busy !== null}
        error={missing ?? problem?.fieldErrors.message}
        attachment={canAttach ? { ...attachment, error: attachment.error ?? problem?.fieldErrors.attachmentIds } : undefined}
      />
      <p id={hintId} className="field__hint">
        {uploading ? clt('send.uploading') : clt('respond.hint')}
      </p>
      {viewer.dialog}
    </FormDialog>
  )
}
