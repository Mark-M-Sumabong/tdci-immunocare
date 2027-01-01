import { CalendarX2 } from 'lucide-react'
import type { DataColumn } from '../../../components/data/DataTable.tsx'
import { PaginatedTable } from '../../../components/data/PaginatedTable.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { formatCount, formatDate } from '../../../utils/format.ts'
import type { Kept } from '../../medical-requests/tracking/hub/useKept.ts'
import { rt } from '../hub/recordsText.ts'
import { ct, daysLeftText } from './complianceText.ts'
import type { AtRiskList, AtRiskRow } from './types.ts'

type AtRiskRecordsTableProps = {
  list: Kept<AtRiskList>
  openId: number | null
  onOpen: (crewId: number) => void
  onPage: (page: number) => void
  /** Left out for those who can't create medical requests. */
  onRequestRenewal?: (crewId: number) => void
}

function columnsFor({ openId, onOpen, onRequestRenewal }: Pick<AtRiskRecordsTableProps, 'openId' | 'onOpen' | 'onRequestRenewal'>): DataColumn<AtRiskRow>[] {
  return [
    { id: 'crewId', header: ct('atRisk.crewId'), cell: (row) => row.employeeNumber },
    {
      id: 'name',
      header: ct('atRisk.name'),
      primary: true,
      cell: (row) => (
        <button type="button" className="records__link" aria-pressed={openId === row.crewId} onClick={() => onOpen(row.crewId)}>
          {row.name}
        </button>
      ),
    },
    { id: 'vessel', header: ct('atRisk.vessel'), cell: (row) => row.vessel ?? ct('vessels.none') },
    { id: 'type', header: ct('atRisk.type'), cell: (row) => row.typeName },
    { id: 'expires', header: ct('atRisk.expires'), cell: (row) => formatDate(row.expiresOn) },
    { id: 'days', header: ct('atRisk.days'), cell: (row) => <StatusBadge tone={row.daysLeft < 0 ? 'danger' : 'warning'} label={daysLeftText(row.daysLeft)} /> },
    {
      id: 'action',
      header: ct('atRisk.action'),
      cell: (row) =>
        row.requestOpen ? (
          <span className="hub__muted">{ct('atRisk.open')}</span>
        ) : onRequestRenewal ? (
          <button type="button" className="button button--small print-hidden" aria-label={ct('atRisk.renewFor', { name: row.name })} onClick={() => onRequestRenewal(row.crewId)}>
            {ct('atRisk.renew')}
          </button>
        ) : (
          rt('none')
        ),
    },
  ]
}

export function AtRiskRecordsTable({ list, openId, onOpen, onPage, onRequestRenewal }: AtRiskRecordsTableProps) {
  const { value, busy, error, retry } = list
  return (
    <Panel title={ct('atRisk.title')} icon={<CalendarX2 size={18} aria-hidden="true" />}>
      <p className="hub__muted records__intro">{ct('atRisk.intro')}</p>
      {error ? (
        <InfoCallout tone="danger" title={ct('atRisk.loadFailed')}>
          <p>{error}</p>
          <button type="button" className="button button--small" onClick={retry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      ) : !value ? (
        <p role="status">{ct('atRisk.loading')}</p>
      ) : (
        <PaginatedTable
          rows={value.items}
          columns={columnsFor({ openId, onOpen, onRequestRenewal })}
          rowKey={(row) => `${row.crewId}-${row.typeCode}`}
          caption={ct('atRisk.title')}
          page={value.page}
          pageSize={value.pageSize}
          total={value.total}
          onPage={onPage}
          busy={busy}
          empty={ct('atRisk.empty')}
          texts={{
            pages: ct('atRisk.pages'),
            previous: ct('atRisk.previous'),
            next: ct('atRisk.next'),
            pageOf: (page, count) => ct('atRisk.pageOf', { page, count }),
            showing: (from, to, total) => ct('atRisk.showing', { from: formatCount(from), to: formatCount(to), total: formatCount(total) }),
          }}
        />
      )}
    </Panel>
  )
}
