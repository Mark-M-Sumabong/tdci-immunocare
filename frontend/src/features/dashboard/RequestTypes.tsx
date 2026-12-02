import { ListOrdered } from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import { formatCount, formatShare, percentOf } from '../../utils/format.ts'
import type { RequestTypeCount } from './requestTypeCounts.ts'
import './RequestTypes.css'

type RequestTypesProps = {
  types: RequestTypeCount[]
  className?: string
}

/** "Top Medical Request Types": share of all requests by type, as horizontal bars. */
export function RequestTypes({ types, className }: RequestTypesProps) {
  const total = types.reduce((sum, t) => sum + t.count, 0)

  return (
    <Panel
      title="Top Medical Request Types"
      icon={<ListOrdered size={18} aria-hidden="true" />}
      className={`panel--center-body${className ? ` ${className}` : ''}`}
    >
      {total === 0 ? (
        <p className="types__empty">No requests in this period.</p>
      ) : (
        <ul className="types">
          {types.map((type, index) => {
            const percent = percentOf(type.count, total) ?? 0
            return (
              <li
                key={type.key}
                className="types__row"
                title={`${formatCount(type.count)} of ${formatCount(total)} requests`}
              >
                <span className="types__label">{type.label}</span>
                <span className="types__bar" aria-hidden="true">
                  <span className={`types__fill types__fill--${Math.min(index, 4)}`} style={{ width: `${percent}%` }} />
                </span>
                <span className="types__value">{formatShare(type.count, total)}</span>
              </li>
            )
          })}
        </ul>
      )}
    </Panel>
  )
}
