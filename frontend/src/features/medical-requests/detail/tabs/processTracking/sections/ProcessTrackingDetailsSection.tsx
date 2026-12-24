import { ListChecks } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { DataTable, type DataColumn } from '../../../../../../components/data/DataTable.tsx'
import { StatusBadge } from '../../../../../../components/feedback/StatusBadge.tsx'
import { formatMoment } from '../../../../create/format.ts'
import { ownerParts, ptText, remarkText, rowName, stepBadge } from '../processTrackingText.ts'
import type { ProcessTrackingDetailsData, ProcessTrackingRow } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

function whenText(row: ProcessTrackingRow): string {
  if (!row.at) {
    return '—'
  }
  return row.status === 'InProgress' ? ptText('details.since', { time: formatMoment(row.at) }) : formatMoment(row.at)
}

/** The columns, built at render so they follow the current language. */
const detailColumns = (): DataColumn<ProcessTrackingRow>[] => [
  { id: 'number', header: ptText('details.columns.number'), cell: (row) => (row.kind === 'step' ? row.number : ''), className: 'process-tracking__number' },
  { id: 'step', header: ptText('details.columns.step'), cell: (row) => (row.kind === 'step' ? <strong>{row.name}</strong> : <span className="process-tracking__sub-event">{rowName(row)}</span>), primary: true },
  {
    id: 'status',
    header: ptText('details.columns.status'),
    cell: (row) => {
      const badge = stepBadge(row.status)
      return <StatusBadge label={badge.label} tone={badge.tone} />
    },
  },
  {
    id: 'owner',
    header: ptText('details.columns.owner'),
    cell: (row) => {
      const { primary, secondary } = ownerParts(row.owner)
      return (
        <span className="process-tracking__owner">
          <span className={row.owner.kind === 'person' ? 'process-tracking__person' : undefined}>{primary}</span>
          {secondary ? <span className="process-tracking__role">{secondary}</span> : null}
        </span>
      )
    },
  },
  { id: 'at', header: ptText('details.columns.at'), cell: whenText, className: 'process-tracking__when' },
  { id: 'remarks', header: ptText('details.columns.remarks'), cell: (row) => remarkText(row.remark) || '—', className: 'process-tracking__remark' },
]

/** Process Tracking Details: each step with its status, who did it (or who is responsible), when, and a remark (D4, D5). */
export function ProcessTrackingDetailsSection({ data }: { data: ProcessTrackingDetailsData | null }) {
  return (
    <Panel title={ptText('details.title')} icon={<ListChecks size={18} aria-hidden="true" />}>
      {data ? (
        <DataTable
          className="process-tracking__table"
          rows={data.rows}
          columns={detailColumns()}
          rowKey={(row) => `${row.kind}:${row.key}`}
          caption={ptText('details.caption')}
        />
      ) : (
        <SectionFailed />
      )}
    </Panel>
  )
}
