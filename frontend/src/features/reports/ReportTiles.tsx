import { CircleCheckBig, Coins, FolderOpen, HeartPulse, Send, Target, Timer } from 'lucide-react'
import { KpiTile } from '../../components/data/KpiTile.tsx'
import { formatCount } from '../../utils/format.ts'
import { formatMoney } from '../../utils/money.ts'
import { countTrend, daysText, daysTrend, monthsText, monthText, percentText, percentTrend, rt, wholePercentText } from './reportText.ts'
import type { ReportCost, ReportPerformance, ReportReadiness, ReportVolume } from './types.ts'

/** Undefined for a section the user may not see, which has no tile; null while loading or after a failure, which the section explains. */
type ReportTilesProps = {
  volume: ReportVolume | null
  readiness: ReportReadiness | null
  performance?: ReportPerformance | null
  cost?: ReportCost | null
  busy: boolean
}

type Period = ReportVolume['period']
const before = ({ previousFrom, previousTo }: Partial<Period> = {}) => (previousFrom && previousTo ? monthsText({ from: previousFrom, to: previousTo }) : null)

/** The period's totals, each with its change on the period before. */
export function ReportTiles({ volume, readiness, performance, cost, busy }: ReportTilesProps) {
  const counted = (what: 'submitted' | 'completed') => {
    const period = before(volume?.period)
    return {
      label: rt(`counts.${what}`),
      value: volume ? formatCount(volume.totals[what]) : rt('none'),
      trend: volume?.previous && period ? countTrend(volume.totals[what], volume.previous[what], period) : undefined,
    }
  }
  const ready = readiness?.readyPercent ?? null
  const readyBefore = readiness?.previousReadyPercent ?? null
  const readyMonth = readiness?.period.previousTo
  const tiles = 4 + (performance === undefined ? 0 : 2) + (cost === undefined ? 0 : 1)
  return (
    <section
      className={`hub__tiles reports__tiles${tiles === 5 || tiles === 6 ? ' reports__tiles--three' : ''}${busy ? ' hub__tiles--busy' : ''}`}
      aria-busy={busy}
      aria-label={rt('tiles.label')}
    >
      <KpiTile {...counted('submitted')} icon={<Send size={20} />} tone="info" />
      <KpiTile {...counted('completed')} icon={<CircleCheckBig size={20} />} tone="success" />
      <KpiTile
        label={rt('tiles.openNow')}
        value={volume ? formatCount(volume.openNow) : rt('none')}
        notes={[rt('tiles.openNowNote')]}
        icon={<FolderOpen size={20} />}
      />
      {performance === undefined ? null : <PerformanceTiles performance={performance} />}
      <KpiTile
        label={rt('tiles.readyCrew')}
        value={ready === null ? rt('none') : percentText(ready)}
        trend={ready !== null && readyBefore !== null && readyMonth ? percentTrend(ready, readyBefore, monthText(readyMonth)) : undefined}
        notes={readiness ? [rt('tiles.readyCrewNote', { month: monthText(readiness.period.to), target: percentText(readiness.targetPercent) })] : []}
        icon={<HeartPulse size={20} />}
        tone="info"
      />
      {cost === undefined ? null : (
        <div className="reports__cost-tile">
          <CostTile cost={cost} />
        </div>
      )}
    </section>
  )
}

function PerformanceTiles({ performance }: { performance: ReportPerformance | null }) {
  const period = before(performance?.period)
  const onTime = performance?.onTime.onTimePercent ?? null
  const onTimeBefore = performance?.previousOnTimePercent ?? null
  const days = performance?.turnaroundDays ?? null
  const daysBefore = performance?.previousTurnaroundDays ?? null
  const { met = 0, breached = 0 } = performance?.onTime ?? {}
  const note = (figure: number | null, text: string) => (performance ? [figure === null ? rt('notEnough') : text] : [])
  return (
    <>
      <KpiTile
        label={rt('tiles.onTime')}
        value={onTime === null ? rt('none') : wholePercentText(onTime)}
        trend={onTime !== null && onTimeBefore !== null && period ? percentTrend(onTime, onTimeBefore, period, true) : undefined}
        notes={note(onTime, rt('tiles.onTimeNote', { met: formatCount(met), total: formatCount(met + breached) }))}
        icon={<Target size={20} />}
        tone="info"
      />
      <KpiTile
        label={rt('tiles.turnaround')}
        value={days === null ? rt('none') : daysText(days)}
        trend={days !== null && daysBefore !== null && period ? daysTrend(days, daysBefore, period) : undefined}
        notes={note(days, rt('tiles.turnaroundNote'))}
        icon={<Timer size={20} />}
        tone="info"
      />
    </>
  )
}

/** The currency most requests are in, with the others under it: they are never added together. No difference, because that is the server's to work out. */
function CostTile({ cost }: { cost: ReportCost | null }) {
  const period = before(cost?.period)
  const [main, ...others] = [...(cost?.currencies ?? [])].filter((c) => c.totals.requests > 0).sort((a, b) => b.totals.requests - a.totals.requests)
  const text = (amount: string, currency: string) => formatMoney({ amount, currency })
  return (
    <KpiTile
      label={rt('tiles.cost')}
      value={main ? text(main.totals.total, main.currency) : rt('none')}
      notes={
        cost && main
          ? [
              ...others.map((other) => rt('tiles.costAlso', { amount: text(other.totals.total, other.currency) })),
              ...(main.previous && main.previous.requests > 0 && period ? [rt('tiles.costBefore', { amount: text(main.previous.total, main.currency), period })] : []),
              rt('tiles.costNote', { count: main.totals.requests, requests: formatCount(main.totals.requests) }),
            ]
          : cost
            ? [rt('tiles.costNone')]
            : []
      }
      icon={<Coins size={20} />}
    />
  )
}
