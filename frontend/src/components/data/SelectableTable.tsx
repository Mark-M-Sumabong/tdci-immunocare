import { ArrowDown, ArrowUp, ArrowUpDown } from 'lucide-react'
import { useId, type ReactNode } from 'react'
import { NumberedPager, type NumberedPagerTexts } from '../navigation/NumberedPager.tsx'
import { DataTable, type DataColumn } from './DataTable.tsx'
import { pageWindow } from './pagination.ts'
import { directionOf, nextSort } from './tableSort.ts'
import './PaginatedTable.css'
import './SelectableTable.css'

/** A column; with `sortKey` its header sorts the list on the server. */
export type SelectableColumn<Row> = DataColumn<Row> & { sortKey?: string }

export type SelectableTableTexts = {
  /** e.g. (1, 10, 248) => "Showing 1–10 of 248 requests". */
  showing: (from: number, to: number, total: number) => string
  pager: NumberedPagerTexts
  /** The narrow screens' drop-down, which stands in for the headers. */
  sortBy: string
  sortOption: (header: string, direction: 'ascending' | 'descending') => string
  /** The header of the selection column, also its label on cards, e.g. "Select". */
  select: string
  /** e.g. "Select every request on this page". */
  selectPage: string
}

export type TableSelection<Row> = {
  isSelected: (row: Row) => boolean
  /** One row, or the whole page. */
  onChange: (rows: readonly Row[], selected: boolean) => void
  /** e.g. (row) => "Select IMC-REQ-2026-001935". */
  rowLabel: (row: Row) => string
}

type SelectableTableProps<Row> = {
  /** The current page's rows, as the server sent them. */
  rows: readonly Row[]
  columns: readonly SelectableColumn<Row>[]
  rowKey: (row: Row) => string | number
  caption: string
  sort: string
  onSort: (sort: string) => void
  /** An order no column stands for, e.g. the one the list opens with; the narrow screens' drop-down offers it first. */
  defaultSort?: { sort: string; label: string }
  /** Without it there are no checkboxes. */
  selection?: TableSelection<Row>
  page: number
  pageSize: number
  /** Rows matching the filters, on every page. */
  total: number
  onPage: (page: number) => void
  texts: SelectableTableTexts
  /** The row whose details are open, highlighted. */
  activeKey?: string | number | null
  empty?: ReactNode
  busy?: boolean
}

const ICONS = { ascending: ArrowUp, descending: ArrowDown, none: ArrowUpDown } as const

/**
 * A table paged and sorted on the server, with a checkbox per row. It holds no state: the sort, the page and the
 * selection are the caller's (the selection can outlive a page). On narrow screens the rows are cards, as in every
 * `DataTable`, and a drop-down replaces the headers.
 */
export function SelectableTable<Row>({
  rows,
  columns,
  rowKey,
  caption,
  sort,
  onSort,
  defaultSort,
  selection,
  page,
  pageSize,
  total,
  onPage,
  texts,
  activeKey = null,
  empty,
  busy = false,
}: SelectableTableProps<Row>) {
  const sortId = useId()
  const range = pageWindow(page, pageSize, total)
  const chosen = selection ? rows.filter(selection.isSelected).length : 0
  const sortable = columns.flatMap(({ sortKey, header }) => (sortKey ? [{ sortKey, header }] : []))

  const shown: DataColumn<Row>[] = columns.map((column) => {
    const { sortKey } = column
    if (!sortKey) {
      return column
    }
    const direction = directionOf(sort, sortKey)
    const Icon = ICONS[direction]
    return {
      ...column,
      sort: direction,
      headerCell: (
        <button type="button" className="selectable-table__sort" onClick={() => onSort(nextSort(sort, sortKey))}>
          {column.header}
          <Icon size={13} aria-hidden="true" className={direction === 'none' ? 'selectable-table__sort-idle' : undefined} />
        </button>
      ),
    }
  })
  if (selection) {
    shown.unshift({
      id: 'select',
      header: texts.select,
      headerCell: (
        <input
          type="checkbox"
          aria-label={texts.selectPage}
          checked={rows.length > 0 && chosen === rows.length}
          ref={(element) => {
            if (element) {
              element.indeterminate = chosen > 0 && chosen < rows.length
            }
          }}
          onChange={(event) => selection.onChange(rows, event.target.checked)}
        />
      ),
      className: 'selectable-table__select',
      cell: (row) => (
        <input
          type="checkbox"
          aria-label={selection.rowLabel(row)}
          checked={selection.isSelected(row)}
          onChange={(event) => selection.onChange([row], event.target.checked)}
        />
      ),
    })
  }

  return (
    <div className="paginated-table selectable-table">
      {sortable.length > 0 && rows.length > 0 ? (
        <div className="selectable-table__sort-by">
          <label htmlFor={sortId}>{texts.sortBy}</label>
          <select id={sortId} className="field__control" value={sort} onChange={(event) => onSort(event.target.value)}>
            {defaultSort ? <option value={defaultSort.sort}>{defaultSort.label}</option> : null}
            {sortable.flatMap(({ sortKey, header }) =>
              (['ascending', 'descending'] as const).map((direction) => (
                <option key={`${sortKey}-${direction}`} value={direction === 'ascending' ? sortKey : `-${sortKey}`}>
                  {texts.sortOption(header, direction)}
                </option>
              )),
            )}
          </select>
        </div>
      ) : null}
      <DataTable
        rows={rows}
        columns={shown}
        rowKey={rowKey}
        caption={caption}
        empty={empty}
        busy={busy}
        rowClassName={(row) => (activeKey !== null && rowKey(row) === activeKey ? 'selectable-table__row--active' : undefined)}
      />
      {range.to > 0 ? (
        <div className="paginated-table__footer">
          <p className="paginated-table__showing" aria-live="polite">
            {texts.showing(range.from, range.to, total)}
          </p>
          <NumberedPager page={page} pageCount={range.pageCount} onPage={onPage} texts={texts.pager} disabled={busy} />
        </div>
      ) : null}
    </div>
  )
}
