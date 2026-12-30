import type { ReactNode } from 'react'
import { SelectableTable, type SelectableColumn } from '../../components/data/SelectableTable.tsx'
import { StatusBadge } from '../../components/feedback/StatusBadge.tsx'
import { appPaths } from '../../routes/appRoute.ts'
import { formatDate } from '../../utils/format.ts'
import { followLink } from '../medical-requests/list/followLink.ts'
import { statusLabel } from '../medical-requests/statusConfig.ts'
import { daysText } from '../workforce-readiness/workforceText.ts'
import { openRowId, type KeyedRow } from './certificateRows.ts'
import { codeText, counted, pt, RENEWAL_TONES, requirementText, STATUS_TONES } from './certificateText.ts'
import type { Certificate } from './types.ts'

type CertificateTableProps = {
  rows: readonly KeyedRow[]
  total: number
  page: number
  pageSize: number
  busy: boolean
  sort: string
  onSort: (sort: string) => void
  onPage: (page: number) => void
  /** The row whose panel is open. */
  openKey: string | null
  onOpen: (row: KeyedRow) => void
  empty: ReactNode
}

/** One row per certificate, held or missing; a click anywhere on a row opens the crew member's panel. */
export function CertificateTable({ rows, total, page, pageSize, busy, sort, onSort, onPage, openKey, onOpen, empty }: CertificateTableProps) {
  return (
    <SelectableTable
      rows={rows}
      columns={columns(openKey, onOpen)}
      rowKey={(row) => row.key}
      caption={pt('table.caption')}
      sort={sort}
      onSort={onSort}
      page={page}
      pageSize={pageSize}
      total={total}
      onPage={onPage}
      texts={{
        showing: (from, to, count) => counted('table.showing', count, { from, to }),
        pager: { label: pt('table.pages'), previous: pt('table.previous'), next: pt('table.next'), page: (number) => pt('table.page', { page: number }) },
        sortBy: pt('table.sortBy'),
        sortOption: (column, direction) => pt(`table.${direction}`, { column }),
        select: pt('table.select'),
        selectPage: pt('table.selectPage'),
      }}
      activeKey={openKey}
      empty={empty}
      busy={busy}
    />
  )
}

function columns(openKey: string | null, onOpen: (row: KeyedRow) => void): SelectableColumn<KeyedRow>[] {
  const column = (id: string) => ({ id, header: pt(`table.columns.${id}`), sortKey: id })
  const muted = (key: string) => <span className="hub__muted">{pt(key)}</span>
  return [
    {
      ...column('crewId'),
      primary: true,
      cell: (row) => (
        <button
          id={openRowId(row.key)}
          type="button"
          className="data-table__open"
          aria-label={pt('table.open', { id: row.crew.employeeNumber })}
          aria-expanded={row.key === openKey}
          onClick={() => onOpen(row)}
        >
          {row.crew.employeeNumber}
        </button>
      ),
    },
    { ...column('name'), cell: ({ crew }) => <span className="hub__strong">{crew.name}</span> },
    { ...column('position'), cell: ({ crew }) => crew.position },
    { ...column('vessel'), className: 'workforce__vessel', cell: ({ crew }) => crew.vessel?.name ?? muted('table.noVessel') },
    {
      ...column('certificate'),
      cell: ({ certificate }) => {
        const requirement = requirementText(certificate)
        return (
          <span className="hub__stack">
            <span>{certificate.name}</span>
            {requirement ? <span className="hub__muted">{requirement}</span> : null}
          </span>
        )
      },
    },
    { ...column('status'), cell: ({ certificate: { status } }) => <StatusBadge label={codeText('status', status)} tone={STATUS_TONES[status] ?? 'neutral'} /> },
    {
      ...column('expiry'),
      className: 'workforce__date',
      cell: ({ certificate: { status, expiresOn, daysLeft } }) =>
        expiresOn ? <Dated date={expiresOn} days={daysLeft} /> : muted(status === 'missing' ? 'none' : 'table.noExpiry'),
    },
    { ...column('renewal'), className: 'workforce__progress', cell: ({ certificate }) => (certificate.renewal ? <RenewalCell certificate={certificate} /> : muted('none')) },
    {
      ...column('joining'),
      className: 'workforce__date',
      cell: ({ crew: { joining } }) => (joining ? <Dated date={joining.date} days={joining.daysToJoining} /> : muted('table.noJoining')),
    },
  ]
}

/** A day, and how far off it is. */
export function Dated({ date, days }: { date: string; days: number | null }) {
  return (
    <span className="hub__stack">
      <span>{formatDate(date)}</span>
      {days === null ? null : <span className="hub__muted">{daysText(days)}</span>}
    </span>
  )
}

/** The request's number, stage and target date only when the server says this user may open it. */
export function RenewalCell({ certificate: { renewal, request } }: { certificate: Certificate }) {
  return (
    <span className="hub__stack">
      {renewal ? <StatusBadge label={codeText('renewal', renewal)} tone={RENEWAL_TONES[renewal] ?? 'neutral'} /> : null}
      {request ? (
        <>
          <a
            className="workforce__link"
            href={appPaths.request(request.id)}
            aria-label={pt('table.openRequest', { number: request.requestNumber })}
            onClick={(event) => followLink(event, appPaths.request(request.id))}
          >
            {request.requestNumber}
          </a>
          <span className="hub__muted">
            {statusLabel(request.stage)} · {pt('table.target', { date: formatDate(request.targetDate) })}
          </span>
        </>
      ) : null}
    </span>
  )
}
