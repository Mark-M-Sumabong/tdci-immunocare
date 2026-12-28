import type { ReactNode } from 'react'
import { ProgressBarCell } from '../../../../components/data/ProgressBarCell.tsx'
import { SelectableTable, type SelectableColumn, type TableSelection } from '../../../../components/data/SelectableTable.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { formatDate, formatMoment } from '../../create/format.ts'
import { PriorityBadge } from '../../PriorityBadge.tsx'
import { appointmentText } from '../../tracking/hub/hubText.ts'
import { CrewCell } from '../../tracking/hub/requestCells.tsx'
import { tableTexts } from '../../tracking/hub/tableTexts.ts'
import type { ApprovalItem, ApprovalsList, ApprovalTimeLeft } from '../types.ts'
import { openItemId } from './queueSelection.ts'
import { counted, kindLabel, qt, statusBadge, timeText } from './queueText.ts'

type ApprovalsTableProps = {
  list: ApprovalsList
  busy: boolean
  onPage: (page: number) => void
  /** Left out for someone who can't decide: there is nothing to do with several rows. */
  selection?: Omit<TableSelection<ApprovalItem>, 'rowLabel'>
  /** The item whose preview is open. */
  openKey: string | null
  onOpen: (item: ApprovalItem) => void
  empty: ReactNode
}

/** The approvals. A click anywhere on a row opens its preview; the order is chosen with the filters. */
export function ApprovalsTable({ list, busy, onPage, selection, openKey, onOpen, empty }: ApprovalsTableProps) {
  return (
    <SelectableTable
      rows={list.items}
      columns={columns(openKey, onOpen)}
      rowKey={(item) => item.itemKey}
      caption={qt('table.caption')}
      sort=""
      onSort={() => undefined}
      selection={selection ? { ...selection, rowLabel: (item) => qt('table.selectRow', { number: item.requestNumber }) } : undefined}
      page={list.page}
      pageSize={list.pageSize}
      total={list.total}
      onPage={onPage}
      texts={{ ...tableTexts((from, to, total) => counted('table.showing', total, { from, to })), selectPage: qt('table.selectPage') }}
      activeKey={openKey}
      empty={empty}
      busy={busy}
    />
  )
}

function columns(openKey: string | null, onOpen: (item: ApprovalItem) => void): SelectableColumn<ApprovalItem>[] {
  const header = (id: string) => qt(`table.columns.${id}`)
  return [
    {
      id: 'request',
      header: header('request'),
      primary: true,
      cell: (item) => {
        const kind = kindLabel(item)
        return (
          <span className="hub__stack">
            <button
              id={openItemId(item.itemKey)}
              type="button"
              className="data-table__open"
              aria-label={kind ? qt('table.openChange', { number: item.requestNumber, kind }) : qt('table.open', { number: item.requestNumber })}
              aria-expanded={item.itemKey === openKey}
              onClick={() => onOpen(item)}
            >
              {item.requestNumber}
            </button>
            {kind ? <span className="hub__muted">{qt('table.level', { kind, level: item.level })}</span> : null}
          </span>
        )
      },
    },
    { id: 'crew', header: header('crew'), cell: (item) => <CrewCell name={item.crew.name} code={item.crew.code} /> },
    {
      id: 'service',
      header: header('service'),
      cell: (item) => (
        <span className="hub__stack">
          <span>{item.serviceType.name}</span>
          <span className="hub__muted">{[item.department.name, item.vesselName].filter(Boolean).join(' · ')}</span>
        </span>
      ),
    },
    { id: 'clinic', header: header('clinic'), cell: (item) => item.clinic?.name ?? <span className="hub__muted">{qt('table.noClinic')}</span> },
    {
      id: 'dates',
      header: header('dates'),
      cell: (item) => {
        const appointment = appointmentText(item.clinic)
        return (
          <span className="hub__stack">
            {appointment ? <span>{appointment}</span> : null}
            <span className={appointment ? 'hub__muted' : undefined}>{qt('table.target', { date: formatDate(item.targetDate) })}</span>
          </span>
        )
      },
    },
    { id: 'priority', header: header('priority'), cell: (item) => <PriorityBadge priority={item.priority} /> },
    {
      id: 'status',
      header: header('status'),
      cell: (item) => (
        <span className="hub__stack">
          <StatusBadge {...statusBadge(item.status)} />
          {item.escalated ? <StatusBadge label={qt('escalated')} tone="danger" /> : null}
        </span>
      ),
    },
    {
      id: 'time',
      header: header('time'),
      cell: (item) =>
        item.time ? (
          <ApprovalTime time={item.time} />
        ) : item.decidedAt ? (
          <span className="hub__muted">{qt('table.decided', { name: item.decidedByName ?? qt('table.someone'), time: formatMoment(item.decidedAt) })}</span>
        ) : (
          <span className="hub__muted">—</span>
        ),
    },
  ]
}

/** The approval's time used, as a bar, with what is left beside it. */
export function ApprovalTime({ time }: { time: ApprovalTimeLeft }) {
  const text = timeText(time)
  return (
    <ProgressBarCell
      percent={time.percent}
      label={qt('time.bar')}
      text={qt('time.spoken', { text, percent: time.percent })}
      shown={text}
      tone={time.overdue ? 'danger' : 'normal'}
    />
  )
}
