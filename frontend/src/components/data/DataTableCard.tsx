import type { ReactNode } from 'react'
import { Panel } from '../Panel.tsx'
import { DataTable, type DataColumn } from './DataTable.tsx'
import './DataTableCard.css'

type DataTableCardProps<Row> = {
  title: string
  titleIcon?: ReactNode
  /** Shown in the title row, e.g. how many there are. */
  action?: ReactNode
  rows: readonly Row[]
  columns: readonly DataColumn<Row>[]
  rowKey: (row: Row) => string | number
  /** A totals row, by column id, as DataTable's. */
  footer?: Partial<Record<string, ReactNode>>
  /** Shown instead of the table when there are no rows. */
  empty: string
  className?: string
}

/** A titled card around a DataTable, which takes its name from the card's title. */
export function DataTableCard<Row>({ title, titleIcon, action, rows, columns, rowKey, footer, empty, className }: DataTableCardProps<Row>) {
  return (
    <Panel title={title} icon={titleIcon} action={action} className={`data-table-card${className ? ` ${className}` : ''}`}>
      {rows.length === 0 ? <p className="data-table-card__empty">{empty}</p> : <DataTable rows={rows} columns={columns} rowKey={rowKey} caption={title} footer={footer} />}
    </Panel>
  )
}
