import { DataTable } from '../../components/data/DataTable.tsx'
import { PeriodLineChart } from '../../components/data/PeriodLineChart.tsx'
import { StatusBadge } from '../../components/feedback/StatusBadge.tsx'
import { formatCount } from '../../utils/format.ts'
import { Numbers, TableHeading, type ExportTable } from './ReportSection.tsx'
import { chartPeriod, daysText, rt, tableMonth, wholePercentText } from './reportText.ts'
import type { ReportOnTime, ReportPerformance } from './types.ts'

/** Whether requests are finished within their SLA, and which step holds them up. */
export function PerformanceReport({ performance, onExport }: { performance: ReportPerformance; onExport?: ExportTable }) {
  const { months, steps, onTime, minimumRequests } = performance
  const isKnown = (figures: ReportOnTime) => figures.met + figures.breached > 0
  return (
    <>
      <p className="hub__muted reports__intro">{rt('performance.intro', { count: minimumRequests })}</p>
      {!months.some((month) => isKnown(month.onTime)) && steps.every((step) => step.requests === 0) ? (
        <p className="hub__note">{rt('performance.empty')}</p>
      ) : (
        <>
          <PeriodLineChart
            title={rt('performance.chart')}
            periods={months.map(chartPeriod)}
            series={[{ id: 'on-time', label: rt('performance.onTimePercent'), values: months.map((month) => month.onTime.onTimePercent ?? null) }]}
            format={wholePercentText}
            gapText={rt('notEnough')}
            max={100}
            ticks={[0, 25, 50, 75, 100]}
            unfinishedText={rt('unfinished')}
          />
          <Numbers name={rt('performance.chart')} onExport={onExport && (() => onExport('months'))}>
            <DataTable
              caption={rt('performance.chart')}
              rows={months}
              rowKey={(row) => row.month}
              columns={[
                { id: 'name', header: rt('month'), primary: true, cell: tableMonth },
                { id: 'met', header: rt('performance.met'), align: 'end', cell: (row) => formatCount(row.onTime.met) },
                { id: 'breached', header: rt('performance.breached'), align: 'end', cell: (row) => formatCount(row.onTime.breached) },
                { id: 'percent', header: rt('performance.onTimePercent'), align: 'end', cell: (row) => wholePercentText(row.onTime.onTimePercent) },
              ]}
              footer={{ name: rt('total'), met: formatCount(onTime.met), breached: formatCount(onTime.breached), percent: wholePercentText(onTime.onTimePercent) }}
            />
          </Numbers>
          <TableHeading title={rt('performance.steps')} onExport={onExport && (() => onExport('steps'))} />
          <p className="hub__muted reports__intro">{rt('performance.stepsIntro')}</p>
          <DataTable
            className="reports__table"
            caption={rt('performance.steps')}
            rows={steps}
            rowKey={(row) => row.step}
            columns={[
              {
                id: 'name',
                header: rt('performance.step'),
                primary: true,
                cell: (row) => (
                  <span className="reports__step">
                    {row.name}
                    {row.slowest ? <StatusBadge tone="warning" label={rt('performance.slowest')} /> : null}
                  </span>
                ),
              },
              { id: 'requests', header: rt('requests'), align: 'end', cell: (row) => formatCount(row.requests) },
              { id: 'median', header: rt('performance.median'), align: 'end', cell: (row) => daysText(row.medianDays) },
              { id: 'target', header: rt('performance.target'), align: 'end', cell: (row) => daysText(row.targetDays) },
              { id: 'percent', header: rt('performance.onTimePercent'), align: 'end', cell: (row) => wholePercentText(row.onTimePercent) },
            ]}
          />
        </>
      )}
    </>
  )
}
