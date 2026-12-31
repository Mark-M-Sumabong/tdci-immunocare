import type { ReactNode } from 'react'
import { DataTable } from './DataTable.tsx'
import './ChangeSummaryTable.css'

/** One field, before and after. Every text comes from the caller (translated). */
export type ChangeRow = {
  id: string
  label: string
  current: ReactNode
  /** The new value, or the control that changes it. */
  updated: ReactNode
  changed: boolean
}

type ChangeSummaryTableProps = {
  /** Names the table for screen readers. */
  caption: string
  rows: readonly ChangeRow[]
  columns: { field: string; current: string; updated: string }
  /** Said after a changed row's name, e.g. "changed": the highlight is colour only. */
  changedText: string
  /** Shown instead of an empty value. */
  emptyValue?: ReactNode
  /** Shown instead of the table without rows, e.g. "No changes yet". */
  empty?: ReactNode
  className?: string
}

/** What a change does, field by field: the value now and the new one side by side, with the changed rows highlighted. */
export function ChangeSummaryTable({ caption, rows, columns, changedText, emptyValue = '—', empty, className }: ChangeSummaryTableProps) {
  const shown = (value: ReactNode) => (value === null || value === undefined || value === '' ? emptyValue : value)
  return (
    <DataTable
      className={`change-summary${className ? ` ${className}` : ''}`}
      caption={caption}
      rows={rows}
      rowKey={(row) => row.id}
      rowClassName={(row) => (row.changed ? 'change-summary__row--changed' : undefined)}
      empty={empty}
      columns={[
        {
          id: 'field',
          header: columns.field,
          primary: true,
          cell: (row) => (
            <>
              {row.label}
              {row.changed ? <span className="visually-hidden"> ({changedText})</span> : null}
            </>
          ),
        },
        { id: 'current', header: columns.current, cell: (row) => shown(row.current) },
        { id: 'updated', header: columns.updated, className: 'change-summary__updated', cell: (row) => shown(row.updated) },
      ]}
    />
  )
}
