import type { ReactNode } from 'react'
import type { DataColumn } from '../../../components/data/DataTable.tsx'
import { PaginatedTable } from '../../../components/data/PaginatedTable.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { appPaths } from '../../../routes/appRoute.ts'
import { formatCount, formatDate } from '../../../utils/format.ts'
import { formatMoment } from '../../medical-requests/create/format.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import { codeText, rt } from '../hub/recordsText.ts'
import { qt, REQUEST_TONES, whatText } from './requestText.ts'
import type { RecordRequestList, RecordRequestRow } from './types.ts'

export type RequestAction = 'reassign' | 'fulfil' | 'cancel'

type RequestsTableProps = {
  list: RecordRequestList
  busy: boolean
  /** The closed view shows when and by whom, instead of the due date. */
  closed: boolean
  markedId: number | null
  onPage: (page: number) => void
  onAction: (action: RequestAction, row: RecordRequestRow) => void
  empty: ReactNode
}

const two = (first: ReactNode, second: string | null) => (
  <div className="hub__stack">
    <span>{first}</span>
    {second ? <span className="hub__muted">{second}</span> : null}
  </div>
)

/** The row's one main step: start what was asked, or open the record update. */
function MainAction({ row }: { row: RecordRequestRow }) {
  const path = row.canStart ? appPaths.crewRecordUpdateNew({ crewId: row.crewId }) : row.canOpen ? appPaths.crewRecordUpdate(row.id) : null
  if (!path) return null
  const action = qt(`actions.${row.canStart ? 'start' : row.status === 'draft' ? 'continue' : 'open'}`)
  return (
    <a className="button button--small" href={path} aria-label={qt('actions.forCrew', { action, name: row.crewName })} onClick={(event) => followLink(event, path)}>
      {action}
    </a>
  )
}

function RowActions({ row, onAction }: { row: RecordRequestRow; onAction: RequestsTableProps['onAction'] }) {
  const more = ([['reassign', row.canReassign], ['fulfil', row.canComplete], ['cancel', row.canCancel]] as const).filter(([, allowed]) => allowed).map(([action]) => action)
  return (
    <div className="record-requests__actions print-hidden">
      <MainAction row={row} />
      {more.length > 0 ? (
        <details className="record-requests__more">
          <summary className="button button--small" aria-label={qt('actions.moreFor', { name: row.crewName })}>
            {qt('actions.more')}
          </summary>
          <div className="record-requests__more-list">
            {more.map((action) => (
              <button key={action} type="button" className="button button--small" onClick={() => onAction(action, row)}>
                {qt(`actions.${action}`)}
              </button>
            ))}
          </div>
        </details>
      ) : null}
    </div>
  )
}

function columnsFor({ closed, markedId, onAction }: Pick<RequestsTableProps, 'closed' | 'markedId' | 'onAction'>): DataColumn<RecordRequestRow>[] {
  const header = (id: string) => qt(`columns.${id}`)
  return [
    {
      id: 'crew',
      header: header('crew'),
      primary: true,
      cell: (row) => {
        const path = appPaths.crewRecordInList(row.crewId, row.employeeNumber)
        return (
          <div className="hub__stack">
            {row.crewActive ? (
              <a href={path} onClick={(event) => followLink(event, path)}>
                {row.crewName}
              </a>
            ) : (
              <span className="hub__strong">{row.crewName}</span>
            )}
            <span className="hub__muted">{[row.employeeNumber, row.crewActive ? (row.vesselName ?? qt('filters.noVessel')) : qt('left')].join(' · ')}</span>
            {row.kind === 'request' && row.id === markedId ? <StatusBadge tone="info" label={qt('marked')} /> : null}
          </div>
        )
      },
    },
    {
      id: 'what',
      header: header('what'),
      cell: (row) => {
        const { title, about } = whatText(row)
        return two(title, about)
      },
    },
    { id: 'reason', header: header('reason'), cell: (row) => two(row.reasonName, row.priority && row.priority !== 'normal' ? codeText('actions.update.priorities', row.priority) : null) },
    {
      id: 'status',
      header: header('status'),
      cell: (row) => (
        <div className="hub__stack">
          <StatusBadge tone={REQUEST_TONES[row.status] ?? 'neutral'} label={codeText('requests.status', row.status)} />
          {row.overdue ? <StatusBadge tone="danger" label={qt('overdue')} /> : null}
        </div>
      ),
    },
    closed
      ? { id: 'closed', header: header('closed'), cell: (row) => two(row.closedAt ? formatMoment(row.closedAt) : rt('none'), row.closedByName) }
      : { id: 'due', header: header('due'), cell: (row) => (row.dueOn ? formatDate(row.dueOn) : rt('none')) },
    { id: 'assignee', header: header('assignee'), cell: (row) => row.assignee?.name ?? rt('none') },
    { id: 'requestedBy', header: header('requestedBy'), cell: (row) => two(row.requestedByName ?? rt('none'), formatMoment(row.requestedAt)) },
    { id: 'actions', header: header('actions'), cell: (row) => <RowActions row={row} onAction={onAction} /> },
  ]
}

export function RequestsTable({ list, busy, closed, markedId, onPage, onAction, empty }: RequestsTableProps) {
  return (
    <PaginatedTable
      rows={list.items}
      columns={columnsFor({ closed, markedId, onAction })}
      // A new version starts the row's menu closed again.
      rowKey={(row) => `${row.kind}-${row.id}-${row.version}`}
      caption={qt('title')}
      page={list.page}
      pageSize={list.pageSize}
      total={list.total}
      onPage={onPage}
      busy={busy}
      empty={empty}
      texts={{
        pages: qt('pages.label'),
        previous: qt('pages.previous'),
        next: qt('pages.next'),
        pageOf: (page, count) => qt('pages.pageOf', { page, count }),
        showing: (from, to, total) => qt('pages.showing', { from: formatCount(from), to: formatCount(to), total: formatCount(total) }),
      }}
    />
  )
}
