import { ListChecks } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { DataTable, type DataColumn } from '../../../../../../components/data/DataTable.tsx'
import { DeltaIndicator } from '../../../../../../components/feedback/DeltaIndicator.tsx'
import { StatusBadge } from '../../../../../../components/feedback/StatusBadge.tsx'
import { formatDays } from '../../../detailText.ts'
import { stepBadge } from '../../processTracking/processTrackingText.ts'
import { slaText, timelinessBadge, varianceParts } from '../slaText.ts'
import type { StepPerformanceData, StepPerformanceRow } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

function actualText(row: StepPerformanceRow): string {
  if (row.notRecorded) {
    return slaText('steps.notRecorded')
  }
  if (row.actualDays === null) {
    return slaText('none')
  }
  const days = formatDays(row.actualDays)
  return row.inProgress ? slaText('steps.soFar', { days }) : slaText('steps.days', { days })
}

const columns = (): DataColumn<StepPerformanceRow>[] => [
  { id: 'number', header: slaText('steps.columns.number'), cell: (row) => row.number, className: 'sla-tab__number' },
  { id: 'step', header: slaText('steps.columns.step'), cell: (row) => row.name, primary: true },
  { id: 'target', header: slaText('steps.columns.target'), cell: (row) => slaText('steps.days', { days: formatDays(row.targetDays) }), align: 'end' },
  {
    id: 'actual',
    header: slaText('steps.columns.actual'),
    cell: (row) => (
      <>
        {actualText(row)}
        {/* Time a clarification waited for its answer, already left out of the figure. */}
        {row.pausedDays ? <span className="sla-tab__paused">{slaText('steps.paused', { days: formatDays(row.pausedDays) })}</span> : null}
      </>
    ),
    align: 'end',
  },
  {
    id: 'variance',
    header: slaText('steps.columns.variance'),
    cell: (row) => {
      if (row.varianceDays === null) {
        return slaText('none')
      }
      const parts = varianceParts(row.varianceDays)
      return <DeltaIndicator value={parts.value} label={parts.label} direction={parts.direction} />
    },
  },
  {
    id: 'timeliness',
    header: slaText('steps.columns.timeliness'),
    cell: (row) => {
      if (!row.timeliness) {
        return slaText('none')
      }
      const badge = timelinessBadge(row.timeliness)
      return <StatusBadge label={badge.label} tone={badge.tone} />
    },
  },
  {
    id: 'status',
    header: slaText('steps.columns.status'),
    cell: (row) => {
      const badge = stepBadge(row.status)
      return <StatusBadge label={badge.label} tone={badge.tone} />
    },
  },
]

/** Step Performance (S2): each step's working time, its variance against its own target, its timeliness and status. */
export function StepPerformanceSection({ data }: { data: StepPerformanceData | null }) {
  return (
    <Panel title={slaText('steps.title')} icon={<ListChecks size={18} aria-hidden="true" />}>
      {data ? (
        <>
          <DataTable
            className="sla-tab__step-table"
            rows={data.rows}
            columns={columns()}
            rowKey={(row) => row.key}
            caption={slaText('steps.caption')}
            empty={<p className="sla-tab__muted">{slaText('steps.empty')}</p>}
          />
          {data.rows.length > 0 ? <p className="sla-tab__note">{slaText('steps.note')}</p> : null}
        </>
      ) : (
        <SectionFailed />
      )}
    </Panel>
  )
}
