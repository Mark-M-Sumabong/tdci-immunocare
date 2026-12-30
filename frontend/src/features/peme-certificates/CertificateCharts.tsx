import { BadgeCheck, CalendarDays } from 'lucide-react'
import { HorizontalBarList } from '../../components/data/HorizontalBarList.tsx'
import { Panel } from '../../components/Panel.tsx'
import { formatCount, formatDate } from '../../utils/format.ts'
import { percentText } from '../workforce-readiness/workforceText.ts'
import { counted, monthName, pt } from './certificateText.ts'
import type { CertificateMonth, CertificateSummary } from './types.ts'

type ExpiryMonthsCardProps = {
  months: readonly CertificateMonth[]
  isShown: (month: CertificateMonth) => boolean
  onChoose: (month: CertificateMonth) => void
}

/** Each month is a button named with its days and figure. The bars look like Workforce Readiness's weeks. */
export function ExpiryMonthsCard({ months, isShown, onChoose }: ExpiryMonthsCardProps) {
  const most = Math.max(0, ...months.map((month) => month.certificates))
  return (
    <Panel title={pt('months.title')} icon={<CalendarDays size={18} aria-hidden="true" />}>
      {most === 0 ? (
        <p className="hub__note">{pt('months.empty')}</p>
      ) : (
        <>
          <p className="hub__muted workforce__intro">{pt('months.intro')}</p>
          <ul className="week-bars" aria-label={pt('months.chart')}>
            {months.map((month, index) => {
              const label = counted('months.month', month.certificates, { from: formatDate(month.from), to: formatDate(month.to) })
              return (
                <li key={month.from}>
                  <button type="button" className="week-bars__week" aria-label={label} title={label} aria-pressed={isShown(month)} onClick={() => onChoose(month)}>
                    <span className="week-bars__plot" aria-hidden="true">
                      <span className="week-bars__total">{month.certificates > 0 ? formatCount(month.certificates) : null}</span>
                      {month.certificates > 0 ? (
                        <span className="week-bars__part week-bars__part--ready" style={{ height: `${(80 * month.certificates) / most}%` }} />
                      ) : null}
                    </span>
                    <span className="week-bars__date" aria-hidden="true">
                      {monthName(month.from)}
                      {index === 0 || month.from.slice(5, 7) === '01' ? (
                        <>
                          <br />
                          {month.from.slice(0, 4)}
                        </>
                      ) : null}
                    </span>
                  </button>
                </li>
              )
            })}
          </ul>
        </>
      )}
    </Panel>
  )
}

/** The same figures as the dashboard's bars. */
export function CertificateTypesCard({ types }: { types: CertificateSummary['types'] }) {
  return (
    <Panel title={pt('types.title')} icon={<BadgeCheck size={18} aria-hidden="true" />}>
      <p className="hub__muted workforce__intro">{pt('types.intro')}</p>
      {types.length === 0 ? (
        <p className="hub__note">{pt('types.empty')}</p>
      ) : (
        <HorizontalBarList
          label={pt('types.title')}
          bars={types.map(({ type, name, valid }) => ({
            id: type,
            label: name,
            percent: valid.percent,
            value: percentText(valid.percent),
            detail: pt('types.of', { count: formatCount(valid.count), outOf: formatCount(valid.outOf) }),
          }))}
        />
      )}
    </Panel>
  )
}
