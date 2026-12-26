import type { ReactNode } from 'react'
import './DataTable.css'

/** One column. The header text is also the field's label on the card layout. */
export type DataColumn<Row> = {
  id: string
  header: string
  /** Shown in the header row instead of `header`, e.g. a sort button; cards still use `header` as the label. */
  headerCell?: ReactNode
  /** Whether and how the rows are sorted by this column (aria-sort); left out where it can't be sorted by. */
  sort?: 'ascending' | 'descending' | 'none'
  cell: (row: Row) => ReactNode
  /** The row's main cell (e.g. the record's number): its first link covers the whole row, and it heads the card. */
  primary?: boolean
  /** Right-aligned, for numbers and dates. */
  align?: 'start' | 'end'
  className?: string
}

type DataTableProps<Row> = {
  rows: readonly Row[]
  columns: readonly DataColumn<Row>[]
  rowKey: (row: Row) => string | number
  /** Names the table for screen readers (visually hidden), e.g. "My requests". */
  caption: string
  /** Shown instead of the table when there are no rows. */
  empty?: ReactNode
  /** True while a new page loads: the old rows stay, dimmed, and the table is marked busy. */
  busy?: boolean
  /**
   * A footer row (e.g. totals), by column id; a column without an entry is left empty. The primary column's entry
   * names the row (e.g. "Total") and heads it, as a row header. The values are the caller's: nothing is added up here.
   */
  footer?: Partial<Record<string, ReactNode>>
  /** An extra class for a row, e.g. the one whose details are open. */
  rowClassName?: (row: Row) => string | undefined
  className?: string
}

/**
 * A plain data table that becomes a list of cards on narrow screens (each cell labelled by its header). It knows
 * nothing about what it lists: the columns render their own cells. When the primary cell holds a link, the whole row
 * is clickable through it, so there is still exactly one link per row for keyboards and screen readers. An optional
 * footer row carries figures the caller worked out (or the server sent), such as totals.
 */
export function DataTable<Row>({ rows, columns, rowKey, caption, empty, busy = false, footer, rowClassName, className }: DataTableProps<Row>) {
  if (rows.length === 0 && empty !== undefined) {
    return <div className={`data-table__empty${className ? ` ${className}` : ''}`}>{empty}</div>
  }

  return (
    <div className={`data-table${busy ? ' data-table--busy' : ''}${className ? ` ${className}` : ''}`}>
      <table className="data-table__table" aria-busy={busy || undefined}>
        <caption className="visually-hidden">{caption}</caption>
        <thead>
          <tr>
            {columns.map((column) => (
              <th key={column.id} scope="col" aria-sort={column.sort} className={column.align === 'end' ? 'data-table__cell--end' : undefined}>
                {column.headerCell ?? column.header}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={rowKey(row)} className={['data-table__row', rowClassName?.(row)].filter(Boolean).join(' ')}>
              {columns.map((column) => {
                const classes = [
                  column.primary ? 'data-table__cell--primary' : '',
                  column.align === 'end' ? 'data-table__cell--end' : '',
                  column.className ?? '',
                ]
                  .filter(Boolean)
                  .join(' ')
                return column.primary ? (
                  <th key={column.id} scope="row" className={classes} data-label={column.header}>
                    {column.cell(row)}
                  </th>
                ) : (
                  <td key={column.id} className={classes || undefined} data-label={column.header}>
                    {column.cell(row)}
                  </td>
                )
              })}
            </tr>
          ))}
        </tbody>
        {footer ? (
          <tfoot>
            <tr className="data-table__footer">
              {columns.map((column) => {
                const classes = column.align === 'end' ? 'data-table__cell--end' : undefined
                return column.primary ? (
                  <th key={column.id} scope="row" className={classes}>
                    {footer[column.id]}
                  </th>
                ) : (
                  <td key={column.id} className={classes} data-label={column.header}>
                    {footer[column.id]}
                  </td>
                )
              })}
            </tr>
          </tfoot>
        ) : null}
      </table>
    </div>
  )
}
