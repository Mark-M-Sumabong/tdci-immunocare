import { AtSign } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { UnreadBadge } from '../../../../../../components/communication/UnreadBadge.tsx'
import { formatMoment } from '../../../../create/format.ts'
import { ct, personName } from '../communicationText.ts'
import type { Notification } from '../types.ts'
import type { Load } from '../useCommunication.ts'

type MentionsPanelProps = {
  mentions: Load<Notification[]>
  onOpen: (notification: Notification) => void
  onRetry: () => void
}

/** The viewer's own notifications on this request (mentions, approver notices, broadcasts): opening one marks it read. */
export function MentionsPanel({ mentions, onOpen, onRetry }: MentionsPanelProps) {
  const unread = mentions.kind === 'loaded' ? mentions.value.filter((item) => !item.read).length : 0
  return (
    <Panel title={ct('mentions.title')} icon={<AtSign size={18} aria-hidden="true" />} className="comm-panel" action={<UnreadBadge count={unread} label={ct('mentions.unread', { count: unread })} />}>
      {mentions.kind === 'loading' ? (
        <p className="comm-status" role="status">
          {ct('loading')}
        </p>
      ) : mentions.kind === 'error' ? (
        <div className="comm-error" role="alert">
          {mentions.message}{' '}
          <button type="button" className="button button--small" onClick={onRetry}>
            {ct('retry')}
          </button>
        </div>
      ) : mentions.value.length === 0 ? (
        <p className="comm-status">{ct('mentions.none')}</p>
      ) : (
        <ul className="comm-mentions">
          {mentions.value.map((item) => (
            <li key={item.id}>
              <button type="button" className={`comm-mention${item.read ? '' : ' comm-mention--unread'}`} onClick={() => onOpen(item)}>
                <span>{ct(`mentions.kinds.${item.kind}`, { name: personName(item.by) })}</span>
                {item.threadSubject ? <span className="comm-muted">{ct('mentions.inThread', { subject: item.threadSubject })}</span> : null}
                <time className="comm-muted" dateTime={item.createdAt}>
                  {formatMoment(item.createdAt)}
                </time>
              </button>
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}
