import { Bell } from 'lucide-react'
import { UnreadBadge } from '../../../../../../components/communication/UnreadBadge.tsx'
import { ct, word } from '../communicationText.ts'
import { unreadFor } from '../conversation.ts'
import { AUDIENCES, type AudienceFilter, type ThreadsData } from '../types.ts'

type AudienceFiltersProps = {
  data: ThreadsData
  value: AudienceFilter
  onChange: (filter: AudienceFilter) => void
}

const FILTERS: readonly AudienceFilter[] = ['all', ...AUDIENCES]

/**
 * All, Internal Team, Clinic, Crew, Approver with their unread counts, then System Notifications (B9). A group of toggle
 * buttons: the chosen one is pressed.
 */
export function AudienceFilters({ data, value, onChange }: AudienceFiltersProps) {
  return (
    <div className="comm-filters" role="group" aria-label={ct('threads.filterLabel')}>
      {FILTERS.map((filter) => {
        const unread = unreadFor(data, filter)
        return (
          <button key={filter} type="button" className="comm-filter" aria-pressed={value === filter} onClick={() => onChange(filter)}>
            <span>{word('audiences', filter)}</span>
            <UnreadBadge count={unread} label={ct('threads.unread', { count: unread })} />
          </button>
        )
      })}
      <button type="button" className="comm-filter comm-filter--system" aria-pressed={value === 'system'} onClick={() => onChange('system')}>
        <Bell size={14} aria-hidden="true" />
        <span>{word('audiences', 'system')}</span>
        {data.systemNotifications > 0 ? <span className="comm-count">{data.systemNotifications}</span> : null}
      </button>
    </div>
  )
}
