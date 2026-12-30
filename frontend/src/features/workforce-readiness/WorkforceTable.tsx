import type { ReactNode } from 'react'
import { SelectableTable, type SelectableColumn } from '../../components/data/SelectableTable.tsx'
import { StatusBadge } from '../../components/feedback/StatusBadge.tsx'
import { appPaths } from '../../routes/appRoute.ts'
import { formatDate } from '../../utils/format.ts'
import { followLink } from '../medical-requests/list/followLink.ts'
import { statusLabel } from '../medical-requests/statusConfig.ts'
import type { WorkforceList, WorkforceRow } from './types.ts'
import { openButtonId } from './openButton.ts'
import { DEFAULT_SORT } from './workforceQuery.ts'
import { blockerText, codeText, counted, daysText, JOINING_TONES, READINESS_TONES, wt } from './workforceText.ts'

type WorkforceTableProps = {
  list: WorkforceList
  busy: boolean
  sort: string
  onSort: (sort: string) => void
  onPage: (page: number) => void
  /** The crew member whose panel is open. */
  openId: number | null
  onOpen: (crew: WorkforceRow) => void
  empty: ReactNode
}

/** The crew with their readiness; a click anywhere on a row opens the panel. Nothing here is clinical: a blocker says what is missing, never a result. */
export function WorkforceTable({ list, busy, sort, onSort, onPage, openId, onOpen, empty }: WorkforceTableProps) {
  return (
    <SelectableTable
      rows={list.items}
      columns={columns(openId, onOpen)}
      rowKey={(crew) => crew.crewId}
      caption={wt('table.caption')}
      sort={sort}
      defaultSort={{ sort: DEFAULT_SORT, label: wt('table.attentionFirst') }}
      onSort={onSort}
      page={list.page}
      pageSize={list.pageSize}
      total={list.total}
      onPage={onPage}
      texts={{
        showing: (from, to, total) => counted('table.showing', total, { from, to }),
        pager: { label: wt('table.pages'), previous: wt('table.previous'), next: wt('table.next'), page: (page) => wt('table.page', { page }) },
        sortBy: wt('table.sortBy'),
        sortOption: (column, direction) => wt(`table.${direction}`, { column }),
        select: wt('table.select'),
        selectPage: wt('table.selectPage'),
      }}
      activeKey={openId}
      empty={empty}
      busy={busy}
    />
  )
}

function columns(openId: number | null, onOpen: (crew: WorkforceRow) => void): SelectableColumn<WorkforceRow>[] {
  const column = (id: string, sortKey?: string) => ({ id, header: wt(`table.columns.${id}`), sortKey })
  const none = <span className="hub__muted">{wt('none')}</span>
  return [
    {
      ...column('crewId', 'crewId'),
      primary: true,
      cell: (crew) => (
        <button
          id={openButtonId(crew.crewId)}
          type="button"
          className="data-table__open"
          aria-label={wt('table.open', { id: crew.employeeNumber })}
          aria-expanded={crew.crewId === openId}
          onClick={() => onOpen(crew)}
        >
          {crew.employeeNumber}
        </button>
      ),
    },
    {
      ...column('name', 'name'),
      cell: (crew) => (
        <span className="hub__stack">
          <span className="hub__strong">{crew.name}</span>
          {crew.needsAttention ? <StatusBadge label={wt('tiles.needs-attention')} tone="danger" /> : null}
        </span>
      ),
    },
    { ...column('position', 'position'), cell: (crew) => crew.position },
    { ...column('vessel', 'vessel'), className: 'workforce__vessel', cell: vesselCell },
    {
      ...column('joining', 'joining'),
      className: 'workforce__date',
      cell: ({ joining }) =>
        joining ? (
          <span className="hub__stack">
            <span>{formatDate(joining.date)}</span>
            <span className="hub__muted">{daysText(joining.daysToJoining)}</span>
          </span>
        ) : (
          <span className="hub__muted">{wt('table.noJoining')}</span>
        ),
    },
    {
      ...column('readiness', 'readiness'),
      cell: ({ readiness }) => <StatusBadge label={codeText('readiness', readiness)} tone={READINESS_TONES[readiness] ?? 'neutral'} />,
    },
    {
      ...column('onJoining', 'onJoining'),
      cell: ({ joining }) =>
        joining ? <StatusBadge label={codeText('onJoining', joining.readiness)} tone={JOINING_TONES[joining.readiness] ?? 'neutral'} /> : none,
    },
    {
      ...column('blocker', 'blocker'),
      className: 'workforce__blocker',
      cell: ({ mainBlocker }) =>
        mainBlocker ? (
          <span className="hub__stack">
            <span>{blockerText(mainBlocker)}</span>
            <span className="hub__muted">{codeText('actor', mainBlocker.actor)}</span>
          </span>
        ) : (
          none
        ),
    },
    { ...column('progress'), className: 'workforce__progress', cell: (crew) => (crew.progress === 'none' ? none : <ProgressCell crew={crew} />) },
  ]
}

/** The next one first, as the vessel order goes by it. */
function vesselCell({ joining, vessel }: WorkforceRow) {
  if (!joining && !vessel) {
    return <span className="hub__muted">{wt('table.noVessel')}</span>
  }
  return (
    <span className="hub__stack">
      {joining ? (
        <>
          <span>{joining.vessel.name}</span>
          <span className="hub__muted">{wt('table.joiningVessel')}</span>
        </>
      ) : null}
      {vessel ? (
        <>
          <span>{vessel.name}</span>
          <span className="hub__muted">{wt('table.onboard')}</span>
        </>
      ) : null}
    </span>
  )
}

/** The request's number, stage and target date only when the server says this user may open it. */
function ProgressCell({ crew: { progress, request } }: { crew: WorkforceRow }) {
  return (
    <span className="hub__stack">
      <StatusBadge label={codeText('progress', progress)} tone={progress === 'late' ? 'warning' : 'info'} />
      {request ? (
        <>
          <a
            className="workforce__link"
            href={appPaths.request(request.id)}
            aria-label={wt('table.openRequest', { number: request.requestNumber })}
            onClick={(event) => followLink(event, appPaths.request(request.id))}
          >
            {request.requestNumber}
          </a>
          <span className="hub__muted">
            {statusLabel(request.stage)} · {wt('table.target', { date: formatDate(request.targetDate) })}
          </span>
        </>
      ) : null}
    </span>
  )
}
