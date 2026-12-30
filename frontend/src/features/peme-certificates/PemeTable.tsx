import type { ReactNode } from 'react'
import { SelectableTable, type SelectableColumn } from '../../components/data/SelectableTable.tsx'
import { StatusBadge, type StatusTone } from '../../components/feedback/StatusBadge.tsx'
import { appPaths } from '../../routes/appRoute.ts'
import { formatDate, formatTime } from '../../utils/format.ts'
import { followLink } from '../medical-requests/list/followLink.ts'
import { Dated } from './CertificateTable.tsx'
import { codeText, counted, pt } from './certificateText.ts'
import { DEFAULT_PEME_SORT } from './pemeQuery.ts'
import type { Peme, PemeOutcome, PemeWait } from './types.ts'

type PemeTableProps = {
  rows: readonly Peme[]
  total: number
  page: number
  pageSize: number
  busy: boolean
  sort: string
  onSort: (sort: string) => void
  onPage: (page: number) => void
  /** Completed ones have an end instead of a step. */
  completed: boolean
  canSeeOutcome: boolean
  empty: ReactNode
}

const WAIT_TONES: Record<PemeWait, StatusTone> = {
  answer: 'warning',
  approval: 'warning',
  missed: 'danger',
  confirmation: 'info',
  appointment: 'neutral',
  examination: 'info',
  results: 'info',
  evaluation: 'warning',
  release: 'info',
  'under-review': 'info',
}
const OUTCOME_TONES: Record<PemeOutcome, StatusTone> = { cleared: 'success', 'conditionally-cleared': 'warning', 'not-cleared': 'danger', pending: 'neutral' }

/** One row per PEME; a click anywhere on a row opens its request page. */
export function PemeTable({ rows, total, page, pageSize, busy, sort, onSort, onPage, completed, canSeeOutcome, empty }: PemeTableProps) {
  return (
    <SelectableTable
      rows={rows}
      columns={columns(completed, canSeeOutcome)}
      rowKey={(row) => row.requestId}
      caption={pt('requests.table.caption')}
      sort={sort}
      onSort={onSort}
      defaultSort={{ sort: DEFAULT_PEME_SORT, label: pt(completed ? 'requests.table.latestFirst' : 'requests.table.attentionFirst') }}
      page={page}
      pageSize={pageSize}
      total={total}
      onPage={onPage}
      texts={{
        showing: (from, to, count) => counted('requests.table.showing', count, { from, to }),
        pager: { label: pt('requests.table.pages'), previous: pt('table.previous'), next: pt('table.next'), page: (number) => pt('table.page', { page: number }) },
        sortBy: pt('table.sortBy'),
        sortOption: (column, direction) => pt(`table.${direction}`, { column }),
        select: pt('table.select'),
        selectPage: pt('requests.table.selectPage'),
      }}
      empty={empty}
      busy={busy}
    />
  )
}

function columns(completed: boolean, canSeeOutcome: boolean): SelectableColumn<Peme>[] {
  const column = (id: string, sortKey?: string) => ({ id, header: pt(`requests.table.columns.${id}`), sortKey })
  const muted = (text: string) => <span className="hub__muted">{text}</span>
  const none = muted(pt('none'))
  const always: SelectableColumn<Peme>[] = [
    {
      ...column('request', 'requestNumber'),
      primary: true,
      cell: ({ requestId, requestNumber }) => (
        <a className="data-table__open" href={appPaths.request(requestId)} onClick={(event) => followLink(event, appPaths.request(requestId))}>
          {requestNumber}
        </a>
      ),
    },
    {
      ...column('crew', 'name'),
      cell: ({ name, employeeNumber, position }) => (
        <span className="hub__stack">
          <span className="hub__strong">{name}</span>
          {muted(`${employeeNumber} · ${position}`)}
        </span>
      ),
    },
    { ...column('clinic', 'clinic'), cell: ({ clinic }) => clinic?.name ?? muted(pt('requests.table.noClinic')) },
    {
      ...column('appointment', 'appointment'),
      className: 'workforce__date',
      cell: ({ appointmentDate, appointmentTime }) =>
        appointmentDate ? (
          <span className="hub__stack">
            <span>{formatDate(appointmentDate)}</span>
            {appointmentTime ? muted(formatTime(appointmentTime)) : null}
          </span>
        ) : (
          none
        ),
    },
    {
      ...column('tests'),
      cell: ({ tests, testsFinished }) => (tests === null || testsFinished === null ? none : pt('requests.table.testsOf', { finished: testsFinished, tests })),
    },
  ]
  const joining: SelectableColumn<Peme> = {
    ...column('joining', 'joining'),
    className: 'workforce__date',
    cell: ({ joining: next }) => (next ? <Dated date={next.date} days={next.daysToJoining} /> : muted(pt('table.noJoining'))),
  }
  if (completed) {
    return [
      ...always,
      { ...column('completed'), className: 'workforce__date', cell: ({ completedOn }) => (completedOn ? formatDate(completedOn) : none) },
      // Without access to outcomes the server doesn't send them.
      ...(canSeeOutcome
        ? [
            { ...column('outcome'), cell: ({ outcome }: Peme) => (outcome ? <StatusBadge label={codeText('requests.outcome', outcome)} tone={OUTCOME_TONES[outcome] ?? 'neutral'} /> : none) },
            { ...column('validUntil'), className: 'workforce__date', cell: ({ validUntil }: Peme) => (validUntil ? formatDate(validUntil) : none) },
          ]
        : []),
      joining,
    ]
  }
  return [
    ...always,
    {
      ...column('waiting', 'waiting'),
      className: 'workforce__progress',
      cell: ({ waitingFor }) =>
        waitingFor ? (
          <span className="hub__stack">
            <StatusBadge label={codeText('requests.waiting', waitingFor)} tone={WAIT_TONES[waitingFor] ?? 'neutral'} />
            {muted(codeText('requests.actor', waitingFor))}
          </span>
        ) : (
          none
        ),
    },
    {
      ...column('since', 'since'),
      className: 'workforce__date',
      cell: ({ since, daysWaiting }) =>
        since ? (
          <span className="hub__stack">
            <span>{formatDate(since)}</span>
            {daysWaiting === null ? null : muted(daysWaiting === 0 ? pt('requests.table.today') : counted('requests.table.days', daysWaiting))}
          </span>
        ) : (
          none
        ),
    },
    {
      ...column('target', 'target'),
      className: 'peme__target',
      cell: ({ targetDate, late }) => (
        <span className="hub__stack">
          <span>{formatDate(targetDate)}</span>
          {late ? <StatusBadge label={pt('requests.late')} tone="danger" /> : null}
        </span>
      ),
    },
    joining,
  ]
}
