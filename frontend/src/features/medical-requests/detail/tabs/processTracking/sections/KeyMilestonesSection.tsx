import { Flag } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { DataTable, type DataColumn } from '../../../../../../components/data/DataTable.tsx'
import { StatusBadge } from '../../../../../../components/feedback/StatusBadge.tsx'
import { formatDate } from '../../../../create/format.ts'
import { milestoneBadge, ptText } from '../processTrackingText.ts'
import type { KeyMilestoneRow, KeyMilestonesData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/** A target not known yet: the later four are set at approval (D2); anything else without one shows a dash. */
function targetText(row: KeyMilestoneRow): string {
  if (row.targetDate) {
    return formatDate(row.targetDate)
  }
  return row.status === 'Pending' ? ptText('milestones.setAtApproval') : '—'
}

const milestoneColumns = (): DataColumn<KeyMilestoneRow>[] => [
  { id: 'milestone', header: ptText('milestones.columns.milestone'), cell: (row) => row.name, primary: true },
  { id: 'target', header: ptText('milestones.columns.target'), cell: targetText, className: 'process-tracking__when' },
  {
    id: 'status',
    header: ptText('milestones.columns.status'),
    cell: (row) => {
      const badge = milestoneBadge(row.status)
      return (
        <span className="process-tracking__milestone-status">
          <StatusBadge label={badge.label} tone={badge.tone} />
          {row.timing ? (
            <span className={`process-tracking__timing process-tracking__timing--${row.timing}`}>{ptText(`milestones.timing.${row.timing}`)}</span>
          ) : null}
        </span>
      )
    },
  },
]

/** Key Milestones & Targets: each milestone's target date on the client's working calendar, and where it stands (D2, D3). */
export function KeyMilestonesSection({ data }: { data: KeyMilestonesData | null }) {
  return (
    <Panel title={ptText('milestones.title')} icon={<Flag size={18} aria-hidden="true" />}>
      {data ? (
        <DataTable
          className="process-tracking__milestones"
          rows={data.rows}
          columns={milestoneColumns()}
          rowKey={(row) => row.key}
          caption={ptText('milestones.caption')}
        />
      ) : (
        <SectionFailed />
      )}
    </Panel>
  )
}
