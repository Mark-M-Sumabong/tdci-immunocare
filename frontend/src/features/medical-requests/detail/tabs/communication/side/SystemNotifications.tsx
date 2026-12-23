import { Bell } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { formatMoment } from '../../../../create/format.ts'
import { eventDetail, eventLabel } from '../../audit/auditText.ts'
import { ct } from '../communicationText.ts'
import type { SystemNotification } from '../types.ts'
import type { Load } from '../useCommunication.ts'

type SystemNotificationsProps = {
  system: Load<SystemNotification[]>
  onRetry: () => void
}

/**
 * System Notifications (B9): the request's automated steps, read from the audit trail with the same texts, so a row
 * the viewer may not see in detail reads the same generic way here. Read-only.
 */
export function SystemNotifications({ system, onRetry }: SystemNotificationsProps) {
  return (
    <Panel title={ct('system.title')} icon={<Bell size={18} aria-hidden="true" />} className="comm-panel">
      <p className="comm-hint">{ct('system.intro')}</p>
      {system.kind === 'loading' ? (
        <p className="comm-status" role="status">
          {ct('loading')}
        </p>
      ) : system.kind === 'error' ? (
        <div className="comm-error" role="alert">
          {system.message}{' '}
          <button type="button" className="button button--small" onClick={onRetry}>
            {ct('retry')}
          </button>
        </div>
      ) : system.value.length === 0 ? (
        <p className="comm-status">{ct('system.none')}</p>
      ) : (
        <ol className="comm-system">
          {system.value.map((row) => (
            <li key={row.id} className="comm-system__item">
              <span className="comm-system__label">{eventLabel(row)}</span>
              <span>{eventDetail(row)}</span>
              <time className="comm-muted" dateTime={row.occurredAt}>
                {formatMoment(row.occurredAt)}
              </time>
            </li>
          ))}
        </ol>
      )}
    </Panel>
  )
}
