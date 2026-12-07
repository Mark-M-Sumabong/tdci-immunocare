import type { ReactNode } from 'react'
import { Panel } from '../Panel'
import './KeyValueCard.css'

/** One row. Every text comes from the caller (translated). */
export type KeyValueRow = {
  id: string
  label: string
  value: ReactNode
  /** A decorative icon before the label. */
  icon?: ReactNode
}

type KeyValueListProps = {
  rows: readonly KeyValueRow[]
  /** Shown instead of an empty value (null, undefined or ''), e.g. "Not provided". */
  emptyValue?: ReactNode
  className?: string
}

const isEmpty = (value: ReactNode) => value === null || value === undefined || value === ''

/** Label and value pairs as a description list, so each value is read with its label. */
export function KeyValueList({ rows, emptyValue = '—', className }: KeyValueListProps) {
  return (
    <dl className={`key-value-list${className ? ` ${className}` : ''}`}>
      {rows.map((row) => (
        <div key={row.id} className="key-value-list__row">
          <dt className="key-value-list__label">
            {row.icon ? (
              <span className="key-value-list__icon" aria-hidden="true">
                {row.icon}
              </span>
            ) : null}
            {row.label}
          </dt>
          <dd className="key-value-list__value">{isEmpty(row.value) ? emptyValue : row.value}</dd>
        </div>
      ))}
    </dl>
  )
}

type KeyValueCardProps = KeyValueListProps & {
  title: string
  titleIcon?: ReactNode
  /** Shown in the title row, e.g. a small link. */
  action?: ReactNode
  /** Shown under the list, e.g. a note. */
  footer?: ReactNode
}

/** A read-only card of label and value pairs, inside the standard Panel. */
export function KeyValueCard({ title, titleIcon, action, footer, className, ...list }: KeyValueCardProps) {
  return (
    <Panel title={title} icon={titleIcon} action={action} className={`key-value-card${className ? ` ${className}` : ''}`}>
      <KeyValueList {...list} />
      {footer ? <div className="key-value-card__footer">{footer}</div> : null}
    </Panel>
  )
}
