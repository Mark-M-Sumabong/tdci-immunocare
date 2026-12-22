import { ListOrdered, TriangleAlert } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { DataTable, type DataColumn } from '../../../../../../components/data/DataTable.tsx'
import { MoneyText } from '../../../../../../components/data/MoneyText.tsx'
import { StatusBadge } from '../../../../../../components/feedback/StatusBadge.tsx'
import { costText } from '../costText.ts'
import type { CostBreakdownData, CostBreakdownRow } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * Cost Breakdown: each priced item with its provider, estimated and actual cost, and the company's and the crew's
 * part, in the order the limit is used up (C4), with the server's totals. An incomplete estimate says how many
 * components have no price. Actual costs are Part B: "—" until clinic billing.
 */
export function CostBreakdownSection({ data }: { data: CostBreakdownData | null }) {
  return (
    <Panel title={costText('breakdown.title')} icon={<ListOrdered size={18} aria-hidden="true" />}>
      {data ? <Breakdown data={data} /> : <SectionFailed />}
    </Panel>
  )
}

function Breakdown({ data }: { data: CostBreakdownData }) {
  const actualPending = data.rows.every((row) => row.actual === null)
  const columns: DataColumn<CostBreakdownRow>[] = [
    {
      id: 'item',
      header: costText('breakdown.item'),
      primary: true,
      cell: (row) => (
        <span className="cost-tab__item">
          {row.item}
          {row.conditional ? <StatusBadge label={costText('breakdown.ifRequired')} tone="neutral" /> : null}
        </span>
      ),
    },
    { id: 'provider', header: costText('breakdown.provider'), cell: (row) => row.provider ?? costText('none') },
    { id: 'estimated', header: costText('breakdown.estimated'), align: 'end', cell: (row) => <MoneyText money={row.estimated} /> },
    { id: 'actual', header: costText('breakdown.actual'), align: 'end', cell: (row) => <MoneyText money={row.actual} /> },
    { id: 'company', header: costText('breakdown.company'), align: 'end', cell: (row) => <MoneyText money={row.company} /> },
    { id: 'crew', header: costText('breakdown.crew'), align: 'end', cell: (row) => <MoneyText money={row.crew} /> },
  ]
  return (
    <>
      {data.incomplete ? (
        <p className="cost-tab__warning" role="note">
          <TriangleAlert size={16} aria-hidden="true" />
          {data.unpricedCount > 0
            ? costText('breakdown.incomplete', { count: data.unpricedCount })
            : costText('breakdown.incompleteNoCount')}
        </p>
      ) : null}
      <DataTable
        className="cost-tab__breakdown"
        caption={costText('breakdown.caption')}
        rows={data.rows}
        rowKey={(row) => row.position}
        columns={columns}
        empty={<p>{costText('breakdown.empty')}</p>}
        footer={{
          item: costText('breakdown.total'),
          estimated: <MoneyText money={data.total.estimated} />,
          actual: <MoneyText money={data.total.actual} />,
          company: <MoneyText money={data.total.company} />,
          crew: <MoneyText money={data.total.crew} />,
        }}
      />
      {actualPending ? <p className="cost-tab__note">{costText('breakdown.actualNote')}</p> : null}
    </>
  )
}
