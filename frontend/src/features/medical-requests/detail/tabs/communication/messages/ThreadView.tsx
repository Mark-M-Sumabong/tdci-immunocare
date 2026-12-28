import { useEffect, useRef } from 'react'
import { Lock } from 'lucide-react'
import { ct, personName, word } from '../communicationText.ts'
import type { Conversation } from '../useCommunication.ts'
import type { Message, MessageAttachment, NoteKind, ThreadSummary, UpdateThreadInput } from '../types.ts'
import { MessageItem, PendingMessageItem } from './MessageItem.tsx'
import { ThreadDetailsMenu } from './ThreadDetailsMenu.tsx'
import { formatMoment } from '../../../../create/format.ts'

/** How close to the bottom (px) still counts as reading the newest messages: new ones then scroll into view. */
const NEAR_BOTTOM_PX = 120

type ThreadViewProps = {
  thread: ThreadSummary
  conversation: Conversation
  focusMessageId: number | null
  onFocusDone: () => void
  canManageThread: boolean
  canViewClinical: boolean
  canMarkAsNote: boolean
  onUpdateThread: (input: UpdateThreadInput) => Promise<string | null>
  onLoadOlder: () => void
  onMarkAsNote: (message: Message, kind: NoteKind) => void
  onEdit: (message: Message, body: string) => Promise<string | null>
  onRetract: (message: Message) => Promise<string | null>
  onOpenFile: (message: Message, file: MessageAttachment) => void
  onDownloadFile: (message: Message, file: MessageAttachment) => void
  /** The composer, under the messages. */
  composer: React.ReactNode
}

/**
 * The open thread: its subject and details, the messages oldest first, and the composer. It opens at the newest
 * message and stays there as new ones arrive, unless the reader scrolled up to read older ones; scrolling to the top
 * loads the page before (a button does the same for keyboard users).
 */
export function ThreadView({
  thread,
  conversation,
  focusMessageId,
  onFocusDone,
  canManageThread,
  canViewClinical,
  canMarkAsNote,
  onUpdateThread,
  onLoadOlder,
  onMarkAsNote,
  onEdit,
  onRetract,
  onOpenFile,
  onDownloadFile,
  composer,
}: ThreadViewProps) {
  const list = useRef<HTMLDivElement>(null)
  const nearBottom = useRef(true)
  // Keeps the reader's place when older messages are added above.
  const heightBeforeOlder = useRef<number | null>(null)

  // New messages at the end: scroll to them if the reader was at the bottom (always on opening the thread).
  useEffect(() => {
    const element = list.current
    if (!element || focusMessageId !== null) {
      return
    }
    if (nearBottom.current) {
      element.scrollTop = element.scrollHeight
    }
  }, [conversation.arrivals, focusMessageId])

  // Older messages added above: keep the same message in view.
  useEffect(() => {
    const element = list.current
    if (element && heightBeforeOlder.current !== null && conversation.older === 'idle') {
      element.scrollTop += element.scrollHeight - heightBeforeOlder.current
      heightBeforeOlder.current = null
    }
  }, [conversation.messages, conversation.older])

  // A new thread opens at the bottom.
  useEffect(() => {
    nearBottom.current = true
  }, [thread.id])

  // The highlighted message is shown once; the highlight goes after a few seconds.
  useEffect(() => {
    if (focusMessageId === null || conversation.status !== 'loaded') {
      return
    }
    const timer = window.setTimeout(onFocusDone, 4000)
    return () => window.clearTimeout(timer)
  }, [focusMessageId, conversation.status, onFocusDone])

  const loadOlder = () => {
    if (list.current) {
      heightBeforeOlder.current = list.current.scrollHeight
    }
    onLoadOlder()
  }

  const onScroll = () => {
    const element = list.current
    if (!element) {
      return
    }
    nearBottom.current = element.scrollHeight - element.scrollTop - element.clientHeight < NEAR_BOTTOM_PX
    if (element.scrollTop < 40 && conversation.hasOlder && conversation.older === 'idle') {
      loadOlder()
    }
  }

  return (
    <section className="comm-thread" aria-labelledby={`comm-thread-${thread.id}`}>
      <header className="comm-thread__head">
        <div>
          <h3 id={`comm-thread-${thread.id}`} className="comm-thread__title">
            {thread.sensitivity === 'Clinical' ? <Lock size={16} aria-hidden="true" /> : null}
            {thread.subject}
          </h3>
          <p className="comm-thread__meta">
            <span className="comm-badge">{word('audiences', thread.audience)}</span>
            {thread.kind === 'Clarification' ? <span className="comm-badge">{ct('threads.clarification')}</span> : null}
            {thread.sensitivity === 'Clinical' ? <span className="comm-badge comm-badge--clinical">{ct('threads.clinical')}</span> : null}
            {thread.status === 'Closed' ? <span className="comm-badge comm-badge--closed">{ct('threads.closed')}</span> : null}
            <span className="comm-muted">{ct('thread.started', { name: personName(thread.createdBy), time: formatMoment(thread.createdAt) })}</span>
          </p>
        </div>
        <ThreadDetailsMenu thread={thread} canManage={canManageThread} canViewClinical={canViewClinical} onUpdate={onUpdateThread} />
      </header>

      <div ref={list} className="comm-thread__messages" onScroll={onScroll} tabIndex={0} aria-label={ct('thread.messagesLabel', { subject: thread.subject })}>
        {conversation.status === 'loading' ? (
          <p className="comm-status" role="status">
            {ct('thread.loadingMessages')}
          </p>
        ) : conversation.status === 'error' ? (
          <p className="comm-error" role="alert">
            {conversation.error}
          </p>
        ) : (
          <>
            {conversation.hasOlder ? (
              <div className="comm-thread__older print-hidden">
                <button type="button" className="button button--small" onClick={loadOlder} disabled={conversation.older === 'loading'}>
                  {conversation.older === 'loading' ? ct('thread.loadingOlder') : ct('thread.loadOlder')}
                </button>
                {conversation.older === 'error' ? <span className="comm-error">{ct('thread.olderFailed')}</span> : null}
              </div>
            ) : null}
            {conversation.messages.length === 0 && conversation.pending.length === 0 ? <p className="comm-status">{ct('thread.none')}</p> : null}
            <ol className="comm-messages" aria-live="polite" aria-relevant="additions">
              {conversation.messages.map((message) => (
                <MessageItem
                  key={message.id}
                  message={message}
                  focused={message.id === focusMessageId}
                  canMarkAsNote={canMarkAsNote}
                  onMarkAsNote={onMarkAsNote}
                  onEdit={onEdit}
                  onRetract={onRetract}
                  onOpenFile={onOpenFile}
                  onDownloadFile={onDownloadFile}
                />
              ))}
              {conversation.pending.map((pending) => (
                <PendingMessageItem key={pending.key} pending={pending} />
              ))}
            </ol>
          </>
        )}
      </div>
      {composer}
    </section>
  )
}
