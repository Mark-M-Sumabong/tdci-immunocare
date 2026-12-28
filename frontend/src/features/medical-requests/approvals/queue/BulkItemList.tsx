import { PriorityBadge } from '../../PriorityBadge.tsx'
import type { ApprovalItem } from '../types.ts'
import { qt } from './queueText.ts'

/** What a bulk action is about to decide, one line each. */
export function BulkItemList({ items }: { items: readonly ApprovalItem[] }) {
  return (
    <ul className="approvals-items" aria-label={qt('bulk.list')} tabIndex={0}>
      {items.map((item) => (
        <li key={item.itemKey}>
          <span className="hub__stack">
            <span className="hub__strong">{item.requestNumber}</span>
            <span className="hub__muted">{[item.crew.name, item.serviceType.name].join(' · ')}</span>
          </span>
          <PriorityBadge priority={item.priority} />
        </li>
      ))}
    </ul>
  )
}
