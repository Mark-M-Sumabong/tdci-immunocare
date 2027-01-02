import { DataTable } from '../../components/data/DataTable.tsx'
import { PeriodLineChart } from '../../components/data/PeriodLineChart.tsx'
import { Numbers } from './ReportSection.tsx'
import { chartPeriod, percentText, rt } from './reportText.ts'
import type { ReportReadiness } from './types.ts'

/** Ready crew per month against the target: the dashboard's own figures, over more months. */
export function ReadinessReport({ readiness, filtered }: { readiness: ReportReadiness; filtered: boolean }) {
  const { months, targetPercent } = readiness
  const figure = (percent: number | null | undefined) => (percent === null || percent === undefined ? rt('noFigure') : percentText(percent))
  const target = rt('readiness.target', { percent: percentText(targetPercent) })
  return (
    <>
      <p className="hub__muted reports__intro">
        {rt('readiness.intro')} {filtered ? <strong>{rt('readiness.unfiltered')}</strong> : null}
      </p>
      {months.every((month) => (month.readyPercent ?? null) === null) ? (
        <p className="hub__note">{rt('readiness.empty')}</p>
      ) : (
        <>
          <PeriodLineChart
            title={`${rt('readiness.chart')}. ${target}`}
            periods={months.map(chartPeriod)}
            series={[{ id: 'ready', label: rt('readiness.series'), values: months.map((month) => month.readyPercent ?? null) }]}
            format={(value) => (Number.isInteger(value) ? `${value}%` : percentText(value))}
            gapText={rt('noFigure')}
            max={100}
            ticks={[0, 25, 50, 75, 100]}
            target={{ value: targetPercent, label: target }}
            unfinishedText={rt('unfinished')}
          />
          <Numbers>
            <DataTable
              caption={`${rt('readiness.chart')}. ${target}`}
              rows={months}
              rowKey={(row) => row.month}
              columns={[
                { id: 'month', header: rt('month'), primary: true, cell: (row) => chartPeriod(row).label },
                { id: 'ready', header: rt('readiness.series'), align: 'end', cell: (row) => figure(row.readyPercent) },
              ]}
            />
          </Numbers>
        </>
      )}
      <p className="hub__muted reports__after">{rt('readiness.rules')}</p>
    </>
  )
}
