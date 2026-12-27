import { CircleAlert, CircleCheck, Info, Lightbulb, TriangleAlert, UserRoundCheck } from 'lucide-react'
import { DataTable } from '../../../../../components/data/DataTable.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { formatMoment } from '../../../create/format.ts'
import type { RequestAnalysisItem, TrackingCardSection } from '../../types.ts'
import { ft } from '../flowText.ts'
import { analysisText } from './trackingTabs.ts'

const ICONS: Record<RequestAnalysisItem['tone'], typeof Info> = {
  success: CircleCheck,
  info: Info,
  warning: TriangleAlert,
  danger: CircleAlert,
}

/** Insight – Request Analysis: rule-based sentences, most urgent first, looking like the SLA tab's insights. */
export function RequestAnalysisCard({ items }: { items: readonly RequestAnalysisItem[] }) {
  const lines = items.map((item) => ({ item, text: analysisText(item) })).filter(({ text }) => text !== '')
  return (
    <Panel title={ft('details.insight')} icon={<Lightbulb size={18} aria-hidden="true" />}>
      {lines.length === 0 ? (
        <p className="hub__note">{ft('details.noInsight')}</p>
      ) : (
        <ul className="sla-tab__insights" aria-label={ft('details.insight')}>
          {lines.map(({ item, text }) => {
            const Icon = ICONS[item.tone] ?? Info
            return (
              <li key={`${item.source}-${item.key}`} className={`sla-tab__insight sla-tab__insight--${item.tone}`}>
                <Icon className="sla-tab__insight-icon" size={16} aria-hidden="true" />
                <span>{text}</span>
              </li>
            )
          })}
        </ul>
      )}
    </Panel>
  )
}

type AssignmentRows = NonNullable<Extract<TrackingCardSection, { type: 'assignmentHistory' }>['data']>['rows']

/** Who was responsible, and until when. A note is there only for viewers who may read the request's messages. */
export function AssignmentHistoryCard({ rows }: { rows: AssignmentRows }) {
  const name = (value: string | null) => value ?? ft('view.someone')
  const withNotes = rows.some((row) => row.note)
  return (
    <Panel title={ft('details.assignments')} icon={<UserRoundCheck size={18} aria-hidden="true" />}>
      <DataTable
        className="track__log"
        rows={rows}
        rowKey={(row) => row.assignedAt}
        caption={ft('details.assignments')}
        empty={ft('details.noAssignments')}
        columns={[
          { id: 'person', header: ft('details.assignmentColumns.person'), primary: true, cell: (row) => name(row.assignee) },
          {
            id: 'from',
            header: ft('details.assignmentColumns.from'),
            cell: (row) => ft('details.assignedBy', { time: formatMoment(row.assignedAt), name: name(row.assignedBy) }),
          },
          {
            id: 'until',
            header: ft('details.assignmentColumns.until'),
            cell: (row) => (row.endedAt ? ft('details.assignedBy', { time: formatMoment(row.endedAt), name: name(row.endedBy) }) : ft('details.now')),
          },
          ...(withNotes ? [{ id: 'note', header: ft('details.assignmentColumns.note'), cell: (row: AssignmentRows[number]) => row.note || '—' }] : []),
        ]}
      />
    </Panel>
  )
}
