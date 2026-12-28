import { ExternalLink, Eye } from 'lucide-react'
import type { ReactNode } from 'react'
import { ProgressBarCell } from '../../../../components/data/ProgressBarCell.tsx'
import { SelectableTable, type SelectableColumn } from '../../../../components/data/SelectableTable.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { appPaths } from '../../../../routes/appRoute.ts'
import { formatMoment } from '../../create/format.ts'
import { followLink } from '../../list/followLink.ts'
import { CrewCell } from '../../tracking/hub/requestCells.tsx'
import { tableTexts } from '../../tracking/hub/tableTexts.ts'
import { qt } from '../queue/queueText.ts'
import type { ApprovalTimeLeft, ClarificationItem, ClarificationsList, ClarificationTab } from '../types.ts'
import { openClarificationId } from './clarificationsQuery.ts'
import { answerTime, clarificationBadge, clarificationCount, clt, nameOr } from './clarificationText.ts'

type ClarificationsTableProps = {
  tab: ClarificationTab
  list: ClarificationsList
  busy: boolean
  onPage: (page: number) => void
  openId: number | null
  onOpen: (item: ClarificationItem) => void
  empty: ReactNode
}

/** One row per clarification. The server orders them: whatever is due first comes first. */
export function ClarificationsTable({ tab, list, busy, onPage, openId, onOpen, empty }: ClarificationsTableProps) {
  return (
    <SelectableTable
      rows={list.items}
      columns={columns(openId, onOpen)}
      rowKey={(item) => item.clarificationId}
      caption={clt(`table.captions.${tab}`)}
      sort=""
      onSort={() => undefined}
      page={list.page}
      pageSize={list.pageSize}
      total={list.total}
      onPage={onPage}
      texts={{ ...tableTexts((from, to, total) => clarificationCount('table.showing', total, { from, to })), selectPage: '' }}
      activeKey={openId}
      empty={empty}
      busy={busy}
    />
  )
}

function columns(openId: number | null, onOpen: (item: ClarificationItem) => void): SelectableColumn<ClarificationItem>[] {
  const header = (id: string) => clt(`table.columns.${id}`)
  return [
    {
      id: 'request',
      header: header('request'),
      primary: true,
      cell: (item) => (
        <span className="hub__stack">
          <button
            id={openClarificationId(item.clarificationId)}
            type="button"
            className="data-table__open"
            aria-label={clt('table.view', { number: item.request.requestNumber })}
            aria-expanded={item.clarificationId === openId}
            onClick={() => onOpen(item)}
          >
            {item.request.requestNumber}
          </button>
          <span className="hub__muted">{clt('table.round', { round: item.round })}</span>
        </span>
      ),
    },
    { id: 'crew', header: header('crew'), cell: ({ request }) => <CrewCell name={request.crew.name} code={request.crew.code} /> },
    {
      id: 'service',
      header: header('service'),
      cell: (item) => (
        <span className="hub__stack">
          <span>{item.request.serviceType.name}</span>
          {item.reasonName ? <span className="hub__muted">{item.reasonName}</span> : null}
        </span>
      ),
    },
    { id: 'deployment', header: header('deployment'), cell: ({ request }) => request.vesselName ?? <span className="hub__muted">{clt('table.noVessel')}</span> },
    {
      id: 'asked',
      header: header('asked'),
      cell: (item) => (
        <span className="hub__stack">
          <span>{item.sentAt ? formatMoment(item.sentAt) : clt('table.notSent')}</span>
          <span className="hub__muted">{nameOr(item.requestedByName)}</span>
        </span>
      ),
    },
    {
      id: 'sla',
      header: header('sla'),
      cell: (item) =>
        item.answeredAt ? (
          <span className="hub__muted">{clt('table.answered', { name: nameOr(item.answeredByName), time: formatMoment(item.answeredAt) })}</span>
        ) : item.time ? (
          <AnswerTime time={item.time} />
        ) : (
          <span className="hub__muted">—</span>
        ),
    },
    { id: 'status', header: header('status'), cell: (item) => <StatusBadge {...clarificationBadge(item.status)} /> },
    {
      id: 'actions',
      header: header('actions'),
      cell: (item) => {
        const { requestId, requestNumber } = item.request
        const href = appPaths.request(requestId, 'clarifications')
        return (
          <span className="clarification-row-actions">
            <button type="button" className="comm-icon-button" aria-label={clt('table.view', { number: requestNumber })} title={clt('table.view', { number: requestNumber })} onClick={() => onOpen(item)}>
              <Eye size={16} aria-hidden="true" />
            </button>
            <a
              className="comm-icon-button"
              href={href}
              aria-label={clt('table.openRequest', { number: requestNumber })}
              title={clt('table.openRequest', { number: requestNumber })}
              onClick={(event) => {
                // The row's own click opens the details.
                event.stopPropagation()
                followLink(event, href)
              }}
            >
              <ExternalLink size={16} aria-hidden="true" />
            </a>
          </span>
        )
      },
    },
  ]
}

/** The time to answer used, as a bar, with what is left beside it. */
export function AnswerTime({ time }: { time: ApprovalTimeLeft }) {
  const text = answerTime(time)
  return (
    <ProgressBarCell
      percent={time.percent}
      label={clt('time.bar')}
      text={qt('time.spoken', { text, percent: time.percent })}
      shown={text}
      tone={time.overdue ? 'danger' : 'normal'}
    />
  )
}
