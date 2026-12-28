import { Hourglass } from 'lucide-react'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import '../../detail/tabs/communication/communicationTab.css'
import { MessageItem } from '../../detail/tabs/communication/messages/MessageItem.tsx'
import type { MessageFileViewer } from '../../detail/tabs/communication/messages/useMessageFileViewer.tsx'
import { clt } from './clarificationText.ts'
import type { ThreadMessages } from './useThreadMessages.ts'

type ClarificationConversationProps = {
  thread: ThreadMessages
  viewer: MessageFileViewer
  /** The people whose answer is awaited; null once there is one. */
  awaiting: readonly string[] | null
}

/** The question, the answer and what else was written, as in Notes & Communication: the same messages, oldest first. */
export function ClarificationConversation({ thread, viewer, awaiting }: ClarificationConversationProps) {
  if (thread.status === 'loading') {
    return <p role="status">{clt('conversation.loading')}</p>
  }
  if (thread.status === 'error') {
    return (
      <InfoCallout tone="danger">
        <p>{clt('conversation.failed', { message: thread.error })}</p>
        <button type="button" className="button button--small" onClick={thread.retry}>
          {clt('send.retry')}
        </button>
      </InfoCallout>
    )
  }
  return (
    <div className="clarification-conversation">
      {thread.hasOlder ? (
        <button type="button" className="button button--small" onClick={thread.loadOlder} disabled={thread.loadingOlder}>
          {clt('conversation.older')}
        </button>
      ) : null}
      <ol className="comm-messages" aria-label={clt('conversation.title')}>
        {thread.messages.map((message) => (
          <MessageItem
            key={message.id}
            message={message}
            focused={false}
            canMarkAsNote={false}
            onMarkAsNote={() => undefined}
            onEdit={thread.edit}
            onRetract={thread.retract}
            onOpenFile={viewer.openFile}
            onDownloadFile={viewer.downloadFile}
          />
        ))}
      </ol>
      {awaiting ? (
        <p className="hub__muted clarification-conversation__awaiting">
          <Hourglass size={14} aria-hidden="true" />
          {clt('conversation.awaiting', { names: awaiting.join(', ') || clt('someone') })}
        </p>
      ) : null}
      {viewer.downloadError ? (
        <p className="comm-error" role="alert">
          {viewer.downloadError}
        </p>
      ) : null}
    </div>
  )
}
