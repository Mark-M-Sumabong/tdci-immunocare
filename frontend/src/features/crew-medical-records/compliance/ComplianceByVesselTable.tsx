import { Ship } from 'lucide-react'
import type { DataColumn } from '../../../components/data/DataTable.tsx'
import { DataTableCard } from '../../../components/data/DataTableCard.tsx'
import { formatCount } from '../../../utils/format.ts'
import { percentText } from '../hub/recordsText.ts'
import { ct } from './complianceText.ts'
import type { VesselCompliance } from './types.ts'

const FIGURES = [
  ['crew', (row: VesselCompliance) => formatCount(row.total)],
  ['compliant', (row: VesselCompliance) => formatCount(row.compliant)],
  ['expiring', (row: VesselCompliance) => formatCount(row.expiringSoon)],
  ['action', (row: VesselCompliance) => formatCount(row.actionRequired)],
  ['nonCompliant', (row: VesselCompliance) => formatCount(row.nonCompliant)],
  ['percent', (row: VesselCompliance) => percentText(row.percent)],
] as const

const columns: DataColumn<VesselCompliance>[] = [
  { id: 'vessel', header: ct('vessels.vessel'), primary: true, cell: (row) => row.name ?? ct('vessels.none') },
  ...FIGURES.map(([id, cell]) => ({ id, header: ct(`vessels.${id}`), align: 'end' as const, cell })),
]

/** One row per vessel, and one for crew without a vessel. The total is the server's. */
export function ComplianceByVesselTable({ vessels, total }: { vessels: readonly VesselCompliance[]; total: VesselCompliance }) {
  return (
    <DataTableCard
      title={ct('vessels.title')}
      titleIcon={<Ship size={18} aria-hidden="true" />}
      rows={vessels}
      columns={columns}
      rowKey={(row) => row.id ?? 'none'}
      empty={ct('vessels.empty')}
      footer={{ vessel: ct('vessels.total'), ...Object.fromEntries(FIGURES.map(([id, cell]) => [id, cell(total)])) }}
    />
  )
}
