import { DataTable, type DataColumn } from '../../components/data/DataTable.tsx'
import { HorizontalBarList } from '../../components/data/HorizontalBarList.tsx'
import { PeriodLineChart } from '../../components/data/PeriodLineChart.tsx'
import { formatCount, formatShare, percentOf } from '../../utils/format.ts'
import { countTicks } from './reportQuery.ts'
import { Numbers, type ExportTable } from './ReportSection.tsx'
import { chartPeriod, rt, tableMonth } from './reportText.ts'
import type { ReportCounts, ReportVolume } from './types.ts'

const COUNTS = ['submitted', 'completed', 'rejected', 'cancelled'] as const

const countColumns = <Row extends { counts: ReportCounts }>(): DataColumn<Row>[] =>
  COUNTS.map((id) => ({ id, header: rt(`counts.${id}`), align: 'end', cell: (row) => formatCount(row.counts[id]) }))

/** How much came in and how much was finished: per month, then by purpose. */
export function VolumeReport({ volume, onExport }: { volume: ReportVolume; onExport?: ExportTable }) {
  const { months, purposes, totals } = volume
  const none = months.every(({ counts }) => COUNTS.every((id) => counts[id] === 0))
  const ticks = countTicks(Math.max(...months.map(({ counts }) => Math.max(counts.submitted, counts.completed))))
  const footer = { name: rt('total'), ...Object.fromEntries(COUNTS.map((id) => [id, formatCount(totals[id])])) }
  return (
    <>
      <p className="hub__muted reports__intro">{rt('volume.intro')}</p>
      {none ? (
        <p className="hub__note">{rt('volume.empty')}</p>
      ) : (
        <>
          <PeriodLineChart
            title={rt('volume.chart')}
            periods={months.map(chartPeriod)}
            series={[
              { id: 'submitted', label: rt('counts.submitted'), values: months.map(({ counts }) => counts.submitted) },
              { id: 'completed', label: rt('counts.completed'), values: months.map(({ counts }) => counts.completed) },
            ]}
            format={formatCount}
            gapText={rt('noFigure')}
            max={ticks[ticks.length - 1]}
            ticks={ticks}
            unfinishedText={rt('unfinished')}
          />
          <Numbers name={rt('volume.chart')} onExport={onExport && (() => onExport('months'))}>
            <DataTable
              caption={rt('volume.chart')}
              rows={months}
              rowKey={(row) => row.month}
              columns={[{ id: 'name', header: rt('month'), primary: true, cell: tableMonth }, ...countColumns<(typeof months)[number]>()]}
              footer={footer}
            />
          </Numbers>
          <h3 className="reports__heading">{rt('volume.purposes')}</h3>
          {purposes.length === 0 ? (
            <p className="hub__note">{rt('volume.purposesEmpty')}</p>
          ) : (
            <>
              <HorizontalBarList
                label={rt('volume.purposes')}
                bars={[...purposes]
                  .sort((a, b) => b.counts.submitted - a.counts.submitted)
                  .map(({ purposeId, name, counts }) => ({
                    id: String(purposeId),
                    label: name,
                    percent: percentOf(counts.submitted, totals.submitted),
                    value: formatCount(counts.submitted),
                    detail: formatShare(counts.submitted, totals.submitted),
                  }))}
              />
              <Numbers name={rt('volume.purposesTable')} onExport={onExport && (() => onExport('purposes'))}>
                <DataTable
                  caption={rt('volume.purposesTable')}
                  rows={purposes}
                  rowKey={(row) => row.purposeId}
                  columns={[{ id: 'name', header: rt('volume.purpose'), primary: true, cell: (row) => row.name }, ...countColumns<(typeof purposes)[number]>()]}
                  footer={footer}
                />
              </Numbers>
            </>
          )}
        </>
      )}
    </>
  )
}
