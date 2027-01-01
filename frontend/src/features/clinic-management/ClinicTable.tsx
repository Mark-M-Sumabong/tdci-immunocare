import type { ReactNode } from 'react'
import { SelectableTable, type SelectableColumn } from '../../components/data/SelectableTable.tsx'
import { StatusBadge } from '../../components/feedback/StatusBadge.tsx'
import { formatCount } from '../../utils/format.ts'
import { ATTENTION_TONES, codeText, counted, ct, nextOpenText, percentText, STATUS_TONES } from './clinicText.ts'
import { openButtonId } from './openButton.ts'
import type { ClinicList, ClinicRow } from './types.ts'

type ClinicTableProps = {
  list: ClinicList
  busy: boolean
  sort: string
  onSort: (sort: string) => void
  onPage: (page: number) => void
  /** The clinic whose panel is open. */
  openId: number | null
  onOpen: (clinic: ClinicRow) => void
  empty: ReactNode
}

/** The clinics; a click anywhere on a row opens the panel. */
export function ClinicTable({ list, busy, sort, onSort, onPage, openId, onOpen, empty }: ClinicTableProps) {
  return (
    <SelectableTable
      rows={list.items}
      columns={columns(openId, onOpen)}
      rowKey={(clinic) => clinic.id}
      caption={ct('table.caption')}
      sort={sort}
      onSort={onSort}
      page={list.page}
      pageSize={list.pageSize}
      total={list.total}
      onPage={onPage}
      texts={{
        showing: (from, to, total) => counted('table.showing', total, { from, to }),
        pager: { label: ct('table.pages'), previous: ct('table.previous'), next: ct('table.next'), page: (page) => ct('table.page', { page }) },
        sortBy: ct('table.sortBy'),
        sortOption: (column, direction) => ct(`table.${direction}`, { column }),
        select: ct('table.select'),
        selectPage: ct('table.selectPage'),
      }}
      activeKey={openId}
      empty={empty}
      busy={busy}
    />
  )
}

function columns(openId: number | null, onOpen: (clinic: ClinicRow) => void): SelectableColumn<ClinicRow>[] {
  const column = (id: string, sortKey?: string) => ({ id, header: ct(`table.columns.${id}`), sortKey })
  const none = <span className="hub__muted">{ct('none')}</span>
  const names = (items: readonly string[]) => (items.length > 0 ? items.join(', ') : none)
  return [
    {
      ...column('name', 'name'),
      primary: true,
      cell: (clinic) => (
        <button
          id={openButtonId(clinic.id)}
          type="button"
          className="data-table__open"
          aria-label={ct('table.open', { name: clinic.name })}
          aria-expanded={clinic.id === openId}
          onClick={() => onOpen(clinic)}
        >
          {clinic.name}
        </button>
      ),
    },
    { ...column('city', 'city'), cell: (clinic) => clinic.city },
    { ...column('services'), className: 'clinics__names', cell: (clinic) => names(clinic.services.map((service) => service.name)) },
    { ...column('accreditations'), className: 'clinics__names', cell: (clinic) => names(clinic.accreditations.map((accreditation) => accreditation.name)) },
    {
      ...column('nextOpen', 'nextOpen'),
      className: 'workforce__date',
      cell: (clinic) => <span className={clinic.nextOpenDay ? undefined : 'hub__muted'}>{nextOpenText(clinic)}</span>,
    },
    {
      ...column('booked', 'booked'),
      cell: ({ booked, bookedPercent }) => (
        <span className="hub__stack">
          <span>{formatCount(booked)}</span>
          {bookedPercent === null ? null : <span className="hub__muted">{percentText(bookedPercent)}</span>}
        </span>
      ),
    },
    { ...column('status', 'status'), cell: ({ status }) => <StatusBadge label={codeText('status', status)} tone={STATUS_TONES[status] ?? 'neutral'} /> },
    {
      ...column('attention', 'attention'),
      className: 'clinics__attention',
      cell: ({ attention: [first, ...others] }) =>
        first ? (
          <span className="hub__stack">
            <StatusBadge label={codeText('attention', first)} tone={ATTENTION_TONES[first] ?? 'warning'} />
            {others.length > 0 ? <span className="hub__muted">{counted('table.more', others.length)}</span> : null}
          </span>
        ) : (
          none
        ),
    },
  ]
}
