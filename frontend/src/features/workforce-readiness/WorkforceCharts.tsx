import { CalendarDays, Construction, ShieldCheck } from 'lucide-react'
import { DonutChart } from '../../components/data/DonutChart.tsx'
import { HorizontalBarList } from '../../components/data/HorizontalBarList.tsx'
import { Panel } from '../../components/Panel.tsx'
import { formatCount, percentOf } from '../../utils/format.ts'
import { BLOCKERS, READINESS, type WorkforceSummary, type WorkforceWeek } from './types.ts'
import { codeText, percentText, shortDate, wt } from './workforceText.ts'

const countOf = (counts: WorkforceSummary['readiness'], code: string) => counts.find((item) => item.code === code)?.count ?? 0

/** Active crew by readiness today, against the company's target. */
export function ReadinessDonutCard({ summary }: { summary: WorkforceSummary }) {
  return (
    <Panel title={wt('donut.title')} icon={<ShieldCheck size={18} aria-hidden="true" />} className="workforce__donut">
      {summary.crew === 0 ? (
        <p className="hub__note">{wt('donut.empty')}</p>
      ) : (
        <DonutChart
          title={wt('donut.chart')}
          slices={READINESS.map((code) => {
            const count = countOf(summary.readiness, code)
            return { id: code, label: codeText('readiness', code), amount: formatCount(count), percent: (percentOf(count, summary.crew) ?? 0).toFixed(1) }
          })}
          total={{ label: wt('donut.total'), amount: percentText(summary.readyNow.percent) }}
          columns={{ item: wt('donut.item'), amount: wt('donut.amount'), percent: wt('donut.percent') }}
        />
      )}
      <p className="hub__note workforce__target">{wt('donut.target', { percent: summary.targetPercent })}</p>
    </Panel>
  )
}

/** Main blockers, each as a share of everyone who has one. */
export function BlockersCard({ blockers }: { blockers: WorkforceSummary['blockers'] }) {
  const total = blockers.reduce((sum, item) => sum + item.count, 0)
  return (
    <Panel title={wt('blockers.title')} icon={<Construction size={18} aria-hidden="true" />}>
      <p className="hub__muted workforce__intro">{wt('blockers.intro')}</p>
      {total === 0 ? (
        <p className="hub__note">{wt('blockers.empty')}</p>
      ) : (
        <HorizontalBarList
          label={wt('blockers.title')}
          bars={BLOCKERS.map((code) => {
            const count = countOf(blockers, code)
            const percent = percentOf(count, total)
            return { id: code, label: codeText('blocker', code), percent, value: formatCount(count), detail: percentText(percent) }
          })}
        />
      )}
    </Panel>
  )
}

type JoiningWeeksCardProps = {
  weeks: readonly WorkforceWeek[]
  isShown: (week: WorkforceWeek) => boolean
  onChoose: (week: WorkforceWeek) => void
}

/** Ready against not ready, by joining week. Each week is a button named with its dates and both figures. */
export function JoiningWeeksCard({ weeks, isShown, onChoose }: JoiningWeeksCardProps) {
  const most = Math.max(0, ...weeks.map((week) => week.ready + week.notReady))
  return (
    <Panel title={wt('weeks.title')} icon={<CalendarDays size={18} aria-hidden="true" />} className="workforce__weeks">
      {most === 0 ? (
        <p className="hub__note">{wt('weeks.empty')}</p>
      ) : (
        <>
          <p className="hub__muted workforce__intro">{wt('weeks.intro')}</p>
          <ul className="week-bars" aria-label={wt('weeks.chart')}>
            {weeks.map((week) => {
              const total = week.ready + week.notReady
              const label = wt('weeks.week', {
                from: shortDate(week.from),
                to: shortDate(week.to),
                ready: formatCount(week.ready),
                notReady: formatCount(week.notReady),
              })
              return (
                <li key={week.from}>
                  <button type="button" className="week-bars__week" aria-label={label} title={label} aria-pressed={isShown(week)} onClick={() => onChoose(week)}>
                    <span className="week-bars__plot" aria-hidden="true">
                      <span className="week-bars__total">{total > 0 ? formatCount(total) : null}</span>
                      {week.notReady > 0 ? <span className="week-bars__part week-bars__part--not-ready" style={{ height: `${(80 * week.notReady) / most}%` }} /> : null}
                      {week.ready > 0 ? <span className="week-bars__part week-bars__part--ready" style={{ height: `${(80 * week.ready) / most}%` }} /> : null}
                    </span>
                    <span className="week-bars__date" aria-hidden="true">
                      {shortDate(week.from)}
                    </span>
                  </button>
                </li>
              )
            })}
          </ul>
          <ul className="week-bars__legend" aria-hidden="true">
            <li>
              <span className="week-bars__swatch week-bars__part--ready" />
              {wt('weeks.ready')}
            </li>
            <li>
              <span className="week-bars__swatch week-bars__part--not-ready" />
              {wt('weeks.notReady')}
            </li>
          </ul>
        </>
      )}
    </Panel>
  )
}
