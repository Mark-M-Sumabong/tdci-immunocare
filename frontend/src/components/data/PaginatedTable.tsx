import type { ReactNode } from 'react'
import { Pager } from '../navigation/Pager.tsx'
import { DataTable, type DataColumn } from './DataTable.tsx'
import { pageWindow } from './pagination.ts'
import './PaginatedTable.css'

export type PaginatedTableTexts = {
  /** Names the page navigation, e.g. "Audit trail pages". */
  pages: string
  previous: string
  next: string
  /** e.g. (2, 5) => "Page 2 of 5". */
  pageOf: (page: number, pageCount: number) => string
  /** e.g. (26, 50, 112) => "Showing 26–50 of 112". */
  showing: (from: number, to: number, total: number) => string
}

type PaginatedTableProps<Row> = {
  /** The current page's rows, as the server sent them. */
  rows: readonly Row[]
  columns: readonly DataColumn<Row>[]
  rowKey: (row: Row) => string | number
  caption: string
  page: number
  pageSize: number
  /** Rows matching the filters, on every page. */
  total: number
  onPage: (page: number) => void
  texts: PaginatedTableTexts
  /** Shown instead of the table when the page has no rows. */
  empty?: ReactNode
  /** True while another page or filter loads: the rows stay, dimmed, and the pager waits. */
  busy?: boolean
  className?: string
}

/**
 * A table paged on the server: the page's rows in a `DataTable` (cards on narrow screens), "Showing x–y of n", and
 * Previous / Next with "Page x of y". It neither sorts nor filters: the server already did, and the caller asks for
 * another page through `onPage`.
 */
export function PaginatedTable<Row>({
  rows,
  columns,
  rowKey,
  caption,
  page,
  pageSize,
  total,
  onPage,
  texts,
  empty,
  busy = false,
  className,
}: PaginatedTableProps<Row>) {
  const range = pageWindow(page, pageSize, total)
  return (
    <div className={`paginated-table${className ? ` ${className}` : ''}`}>
      <DataTable rows={rows} columns={columns} rowKey={rowKey} caption={caption} empty={empty} busy={busy} />
      {total > 0 || page > 1 ? (
        <div className="paginated-table__footer">
          {range.to > 0 ? (
            <p className="paginated-table__showing" aria-live="polite">
              {texts.showing(range.from, range.to, total)}
            </p>
          ) : (
            <span />
          )}
          <Pager
            page={page}
            hasMore={page < range.pageCount}
            onPage={onPage}
            label={texts.pages}
            previousText={texts.previous}
            nextText={texts.next}
            pageText={(current) => texts.pageOf(current, range.pageCount)}
            disabled={busy}
          />
        </div>
      ) : null}
    </div>
  )
}
