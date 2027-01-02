import { DataTable, type DataColumn } from '../../components/data/DataTable.tsx'
import { MoneyText } from '../../components/data/MoneyText.tsx'
import { PeriodLineChart } from '../../components/data/PeriodLineChart.tsx'
import { formatCount } from '../../utils/format.ts'
import { formatMoney } from '../../utils/money.ts'
import { countTicks, drawnAmount } from './reportQuery.ts'
import { Numbers, TableHeading, type ExportTable } from './ReportSection.tsx'
import { chartPeriod, rt, shortAmount, tableMonth } from './reportText.ts'
import type { ReportAmounts, ReportCost, ReportCurrency } from './types.ts'

const AMOUNTS = ['total', 'company', 'crew'] as const

/** What the completed requests were estimated to cost, per currency. The amounts are the server's: nothing is added up here. */
export function CostReport({ cost, onExport }: { cost: ReportCost; onExport?: ExportTable }) {
  const { completed, leftOut, currencies, minimumRequests } = cost
  return (
    <>
      <p className="hub__muted reports__intro">{rt('cost.intro', { count: minimumRequests })}</p>
      {leftOut > 0 ? <p className="hub__note reports__intro">{rt('cost.leftOut', { left: formatCount(leftOut), count: completed, completed: formatCount(completed) })}</p> : null}
      {currencies.length === 0 ? (
        <p className="hub__note">{rt('cost.empty')}</p>
      ) : (
        currencies.map((currency) => <CurrencyReport key={currency.currency} report={currency} several={currencies.length > 1} onExport={onExport} />)
      )}
    </>
  )
}

function CurrencyReport({ report, several, onExport }: { report: ReportCurrency; several: boolean; onExport?: ExportTable }) {
  const { currency, months, purposes, clinics, totals } = report
  const titled = (key: string) => (several ? rt('cost.inCurrency', { title: rt(key), currency }) : rt(key))
  const money = (amount: string | null | undefined) => (amount ? <MoneyText money={{ amount, currency }} /> : rt('notEnough'))
  const columns = <Row extends { amounts: ReportAmounts }>(): DataColumn<Row>[] => [
    { id: 'requests', header: rt('requests'), align: 'end', cell: (row) => formatCount(row.amounts.requests) },
    ...AMOUNTS.map((id): DataColumn<Row> => ({ id, header: rt(`cost.${id}`), align: 'end', cell: (row) => money(row.amounts[id]) })),
    { id: 'median', header: rt('cost.median'), align: 'end', cell: (row) => (row.amounts.requests === 0 ? rt('none') : money(row.amounts.medianTotal)) },
  ]
  const footer = {
    name: rt('total'),
    requests: formatCount(totals.requests),
    ...Object.fromEntries(AMOUNTS.map((id) => [id, money(totals[id])])),
    median: totals.requests === 0 ? rt('none') : money(totals.medianTotal),
  }
  // A month without estimates is a gap: ₱0 would say its requests were free.
  const drawn = months.map(({ amounts }) => (amounts.requests === 0 ? null : drawnAmount(amounts.total)))
  const ticks = countTicks(Math.max(...drawn.map((amount) => amount ?? 0)))
  const groups = [
    { table: 'purposes', rows: purposes, column: 'volume.purpose' },
    // Left out by the server for those who may not compare clinics.
    ...(clinics ? [{ table: 'clinics', rows: clinics, column: 'clinics.clinic' }] : []),
  ]
  return (
    <div className="reports__currency">
      <PeriodLineChart
        title={titled('cost.chart')}
        periods={months.map(chartPeriod)}
        series={[{ id: 'total', label: titled('cost.total'), values: drawn, texts: months.map(({ amounts }) => (amounts.requests === 0 ? rt('cost.noEstimates') : formatMoney({ amount: amounts.total, currency }))) }]}
        format={(tick) => shortAmount(tick, currency)}
        gapText={rt('cost.noEstimates')}
        max={ticks[ticks.length - 1]}
        ticks={ticks}
        unfinishedText={rt('unfinished')}
      />
      <Numbers name={titled('cost.chart')} onExport={onExport && (() => onExport('months'))}>
        <DataTable
          caption={titled('cost.chart')}
          rows={months}
          rowKey={(row) => row.month}
          columns={[{ id: 'name', header: rt('month'), primary: true, cell: tableMonth }, ...columns<(typeof months)[number]>()]}
          footer={footer}
        />
      </Numbers>
      {groups.map(({ table, rows, column }) =>
        rows.length === 0 ? null : (
          <div key={table}>
            <TableHeading title={titled(`cost.${table}`)} onExport={onExport && (() => onExport(table))} />
            <DataTable
              className="reports__table"
              caption={titled(`cost.${table}`)}
              rows={rows}
              rowKey={(row) => row.id}
              columns={[{ id: 'name', header: rt(column), primary: true, cell: (row) => row.name }, ...columns<(typeof rows)[number]>()]}
              footer={footer}
            />
          </div>
        ),
      )}
    </div>
  )
}
