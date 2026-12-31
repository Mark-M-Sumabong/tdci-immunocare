import type { ReactNode } from 'react'
import { SelectableTable, type SelectableColumn, type TableSelection } from '../../../components/data/SelectableTable.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { formatDate } from '../../../utils/format.ts'
import type { CrewRecordList, CrewRecordRow } from '../types.ts'
import { openButtonId } from './openButton.ts'
import { codeText, COMPLIANCE_TONES, counted, ht, MEDICAL_STATUS_TONES, rt } from './recordsText.ts'

type RecordsTableProps = {
  list: CrewRecordList
  busy: boolean
  sort: string
  onSort: (sort: string) => void
  onPage: (page: number) => void
  selection: Omit<TableSelection<CrewRecordRow>, 'rowLabel'>
  openId: number | null
  onOpen: (crew: CrewRecordRow) => void
  empty: ReactNode
}

/** The crew. A click anywhere on a row opens its preview; the checkboxes are for the export and Quick Access. */
export function RecordsTable({ list, busy, sort, onSort, onPage, selection, openId, onOpen, empty }: RecordsTableProps) {
  return (
    <SelectableTable
      rows={list.items}
      columns={columns(openId, onOpen)}
      rowKey={(crew) => crew.crewId}
      caption={ht('table.caption')}
      sort={sort}
      onSort={onSort}
      selection={{ ...selection, rowLabel: (crew) => ht('table.selectRow', { id: crew.employeeNumber }) }}
      page={list.page}
      pageSize={list.pageSize}
      total={list.total}
      onPage={onPage}
      texts={{
        showing: (from, to, total) => counted('table.showing', total, { from, to }),
        pager: { label: ht('table.pages'), previous: ht('table.previous'), next: ht('table.next'), page: (page) => ht('table.page', { page }) },
        sortBy: ht('table.sortBy'),
        sortOption: (column, direction) => ht(`table.${direction}`, { column }),
        select: ht('table.select'),
        selectPage: ht('table.selectPage'),
      }}
      activeKey={openId}
      empty={empty}
      busy={busy}
    />
  )
}

function columns(openId: number | null, onOpen: (crew: CrewRecordRow) => void): SelectableColumn<CrewRecordRow>[] {
  const header = (id: string) => ht(`table.columns.${id}`)
  return [
    {
      id: 'crewId',
      header: header('crewId'),
      sortKey: 'crewId',
      primary: true,
      cell: (crew) => (
        <button
          id={openButtonId(crew.crewId)}
          type="button"
          className="data-table__open"
          aria-label={ht('table.open', { id: crew.employeeNumber })}
          aria-expanded={crew.crewId === openId}
          onClick={() => onOpen(crew)}
        >
          {crew.employeeNumber}
        </button>
      ),
    },
    { id: 'name', header: header('name'), sortKey: 'name', cell: (crew) => <span className="hub__strong">{crew.name}</span> },
    { id: 'rank', header: header('rank'), sortKey: 'rank', cell: (crew) => crew.rank },
    {
      id: 'vessel',
      header: header('vessel'),
      sortKey: 'vessel',
      cell: ({ vessel }) =>
        vessel ? (
          <span className="hub__stack">
            <span>{vessel.name}</span>
            <span className="hub__muted">{codeText('assignment', vessel.assignment)}</span>
          </span>
        ) : (
          <span className="hub__muted">{rt('assignment.none')}</span>
        ),
    },
    {
      id: 'status',
      header: header('status'),
      sortKey: 'status',
      cell: (crew) => (
        <span className="hub__stack">
          <StatusBadge label={codeText('medicalStatus', crew.medicalStatus)} tone={MEDICAL_STATUS_TONES[crew.medicalStatus] ?? 'neutral'} />
          {crew.updateRequested ? <span className="hub__muted">{ht('table.updateRequested')}</span> : null}
          {crew.updatePending ? <span className="hub__muted">{ht('table.updatePending')}</span> : null}
          {crew.reviewDue ? <span className="hub__muted">{ht('table.reviewDue')}</span> : null}
        </span>
      ),
    },
    {
      id: 'nextExpiry',
      header: header('nextExpiry'),
      sortKey: 'nextExpiry',
      cell: (crew) => (crew.nextExpiry ? formatDate(crew.nextExpiry) : <span className="hub__muted">{rt('none')}</span>),
    },
    {
      id: 'compliance',
      header: header('compliance'),
      sortKey: 'compliance',
      cell: (crew) => (
        <span className="hub__stack">
          <StatusBadge label={codeText('compliance', crew.compliance)} tone={COMPLIANCE_TONES[crew.compliance] ?? 'neutral'} />
        </span>
      ),
    },
  ]
}
