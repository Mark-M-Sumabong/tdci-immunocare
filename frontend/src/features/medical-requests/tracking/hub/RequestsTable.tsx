import type { ReactNode } from 'react'
import { ProgressBarCell } from '../../../../components/data/ProgressBarCell.tsx'
import { SelectableTable, type SelectableColumn, type TableSelection } from '../../../../components/data/SelectableTable.tsx'
import type { TrackingItem, TrackingList } from '../types.ts'
import { appointmentText, counted, ht } from './hubText.ts'
import { CrewCell, StatusCell } from './requestCells.tsx'
import { openButtonId, tableTexts } from './tableTexts.ts'

type RequestsTableProps = {
  list: TrackingList
  busy: boolean
  sort: string
  onSort: (sort: string) => void
  onPage: (page: number) => void
  selection: Omit<TableSelection<TrackingItem>, 'rowLabel'>
  /** The request whose preview is open. */
  openId: number | null
  onOpen: (request: TrackingItem) => void
  empty: ReactNode
}

/** The requests. A click anywhere on a row opens its preview; the checkboxes are for export and print only. */
export function RequestsTable({ list, busy, sort, onSort, onPage, selection, openId, onOpen, empty }: RequestsTableProps) {
  return (
    <SelectableTable
      rows={list.items}
      columns={columns(openId, onOpen)}
      rowKey={(request) => request.id}
      caption={ht('table.caption')}
      sort={sort}
      onSort={onSort}
      selection={{ ...selection, rowLabel: (request) => ht('table.selectRow', { number: request.requestNumber }) }}
      page={list.page}
      pageSize={list.pageSize}
      total={list.total}
      onPage={onPage}
      texts={tableTexts((from, to, total) => counted('table.showing', total, { from, to }))}
      activeKey={openId}
      empty={empty}
      busy={busy}
    />
  )
}

function columns(openId: number | null, onOpen: (request: TrackingItem) => void): SelectableColumn<TrackingItem>[] {
  const header = (id: string) => ht(`table.columns.${id}`)
  return [
    {
      id: 'request',
      header: header('request'),
      sortKey: 'requested',
      primary: true,
      cell: (request) => (
        <button
          id={openButtonId(request.id)}
          type="button"
          className="data-table__open"
          aria-label={ht('table.open', { number: request.requestNumber })}
          aria-expanded={request.id === openId}
          onClick={() => onOpen(request)}
        >
          {request.requestNumber}
        </button>
      ),
    },
    { id: 'crew', header: header('crew'), sortKey: 'crew', cell: (request) => <CrewCell name={request.crew.name} code={request.crew.code} /> },
    { id: 'serviceType', header: header('serviceType'), cell: (request) => request.serviceType.name },
    { id: 'clinic', header: header('clinic'), cell: (request) => request.clinic?.name ?? <span className="hub__muted">{ht('table.noClinic')}</span> },
    {
      id: 'appointment',
      header: header('appointment'),
      sortKey: 'appointment',
      cell: (request) => appointmentText(request.clinic) ?? <span className="hub__muted">{ht('table.noAppointment')}</span>,
    },
    { id: 'status', header: header('status'), sortKey: 'status', cell: (request) => <StatusCell request={request} /> },
    {
      id: 'progress',
      header: header('progress'),
      cell: ({ progress }) => (
        <ProgressBarCell
          percent={progress.percent}
          label={header('progress')}
          text={ht('table.progress', { completed: progress.completed, total: progress.total })}
        />
      ),
    },
  ]
}
