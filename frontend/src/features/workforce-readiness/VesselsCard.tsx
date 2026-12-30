import { Ship } from 'lucide-react'
import { DataTable, type DataColumn } from '../../components/data/DataTable.tsx'
import { Panel } from '../../components/Panel.tsx'
import { formatCount, formatDate } from '../../utils/format.ts'
import type { WorkforceVessel } from './types.ts'
import { wt } from './workforceText.ts'

type VesselsCardProps = {
  vessels: readonly WorkforceVessel[]
  /** The vessel the list is filtered to. */
  shownId: number | null
  onChoose: (vessel: WorkforceVessel) => void
}

/** One row per vessel with a joining to come, the soonest first. A click anywhere on a row filters the list. */
export function VesselsCard({ vessels, shownId, onChoose }: VesselsCardProps) {
  const header = (id: string) => wt(`vessels.columns.${id}`)
  const columns: DataColumn<WorkforceVessel>[] = [
    {
      id: 'vessel',
      header: header('vessel'),
      primary: true,
      cell: (row) => (
        <button
          type="button"
          className="data-table__open"
          title={wt('vessels.open', { name: row.vessel.name })}
          aria-pressed={row.vessel.id === shownId}
          onClick={() => onChoose(row)}
        >
          {row.vessel.name}
        </button>
      ),
    },
    { id: 'joiningSoon', header: header('joiningSoon'), align: 'end', cell: (row) => formatCount(row.joiningSoon) },
    { id: 'ready', header: header('ready'), align: 'end', cell: (row) => formatCount(row.ready) },
    { id: 'notReady', header: header('notReady'), align: 'end', cell: (row) => formatCount(row.notReady) },
    { id: 'next', header: header('next'), align: 'end', cell: (row) => formatDate(row.nextJoining) },
  ]
  return (
    <Panel title={wt('vessels.title')} icon={<Ship size={18} aria-hidden="true" />} className="workforce__vessels">
      <p className="hub__muted workforce__intro">{wt('vessels.intro')}</p>
      <DataTable
        rows={vessels}
        columns={columns}
        rowKey={(row) => row.vessel.id}
        caption={wt('vessels.caption')}
        rowClassName={(row) => (row.vessel.id === shownId ? 'workforce__row--active' : undefined)}
        empty={wt('vessels.empty')}
      />
    </Panel>
  )
}
