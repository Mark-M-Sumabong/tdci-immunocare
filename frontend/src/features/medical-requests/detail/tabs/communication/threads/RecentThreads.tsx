import { Lock, Plus } from 'lucide-react'
import { UnreadBadge } from '../../../../../../components/communication/UnreadBadge.tsx'
import { formatMoment } from '../../../../create/format.ts'
import { ct, word } from '../communicationText.ts'
import type { ThreadSummary } from '../types.ts'

type RecentThreadsProps = {
  threads: readonly ThreadSummary[]
  /** The filter's name for the empty message, or null for All. */
  audienceName: string | null
  selectedId: number | null
  onSelect: (threadId: number) => void
  /** Shown when the user may start threads. */
  onNewThread: (() => void) | null
}

/** The filter's threads, most recent first: subject, audience, last activity and unread count. */
export function RecentThreads({ threads, audienceName, selectedId, onSelect, onNewThread }: RecentThreadsProps) {
  return (
    <div className="comm-recent">
      <div className="comm-recent__head">
        <h3 className="comm-subtitle">{ct('threads.recent')}</h3>
        {onNewThread ? (
          <button type="button" className="button button--small button--primary print-hidden" onClick={onNewThread}>
            <Plus size={16} aria-hidden="true" />
            {ct('threads.newThread')}
          </button>
        ) : null}
      </div>
      {threads.length === 0 ? (
        <p className="comm-status">{audienceName ? ct('threads.noneForAudience', { audience: audienceName }) : ct('threads.none')}</p>
      ) : (
        <ul className="comm-thread-list">
          {threads.map((thread) => {
            const selected = thread.id === selectedId
            return (
              <li key={thread.id}>
                <button
                  type="button"
                  className={`comm-thread-item${selected ? ' comm-thread-item--selected' : ''}${thread.unread > 0 ? ' comm-thread-item--unread' : ''}`}
                  aria-current={selected ? 'true' : undefined}
                  onClick={() => onSelect(thread.id)}
                >
                  <span className="comm-thread-item__subject">
                    {thread.sensitivity === 'Clinical' ? <Lock size={14} aria-label={ct('threads.clinical')} /> : null}
                    {thread.subject}
                  </span>
                  <span className="comm-thread-item__meta">
                    <span className="comm-badge">{word('audiences', thread.audience)}</span>
                    {thread.kind === 'Clarification' ? <span className="comm-badge">{ct('threads.clarification')}</span> : null}
                    {thread.status === 'Closed' ? <span className="comm-badge comm-badge--closed">{ct('threads.closed')}</span> : null}
                    <span className="comm-muted">{formatMoment(thread.lastActivityAt)}</span>
                  </span>
                  <UnreadBadge count={thread.unread} label={ct('threads.unread', { count: thread.unread })} />
                </button>
              </li>
            )
          })}
        </ul>
      )}
    </div>
  )
}
