import { BadgeCheck, CalendarClock, FileClock, RefreshCw, ShieldCheck, TriangleAlert } from 'lucide-react'
import { KpiTile } from '../../../components/data/KpiTile.tsx'
import { formatCount, formatOneDecimal } from '../../../utils/format.ts'
import { counted, countTrend, gapTrend, ht, percentText, rateTrend, rt } from '../hub/recordsText.ts'
import { ct } from './complianceText.ts'
import type { ComplianceReport } from './types.ts'

/** The six tiles, for the crew the filters leave. Each has its change over the chosen period. */
export function ComplianceTiles({ report, busy }: { report: ComplianceReport; busy: boolean }) {
  const { compliant, validClearances, expiringSoon, needsAction, pendingUpdates, renewalGap: gap } = report
  const share = (percent: number | null) => (percent === null ? [] : [ht('tiles.ofCrew', { percent: formatOneDecimal(percent) })])
  return (
    <section className={`hub__tiles${busy ? ' hub__tiles--busy' : ''}`} aria-busy={busy} aria-label={ct('tiles.label')}>
      <KpiTile
        icon={<ShieldCheck size={20} />}
        tone={compliant.percent === null ? 'neutral' : compliant.percent >= report.targetPercent ? 'success' : 'warning'}
        value={percentText(compliant.percent)}
        label={ct('tiles.rate')}
        notes={[ct('tiles.rateNote', { count: formatCount(compliant.count), total: formatCount(report.totalCrew), target: report.targetPercent })]}
        trend={rateTrend(compliant)}
      />
      <KpiTile
        icon={<BadgeCheck size={20} />}
        tone="success"
        value={formatCount(validClearances.count)}
        label={ct('tiles.clearances')}
        notes={share(validClearances.percent)}
        trend={countTrend(validClearances)}
      />
      <KpiTile
        icon={<CalendarClock size={20} />}
        tone="warning"
        value={formatCount(expiringSoon.count)}
        label={ct('tiles.expiring')}
        notes={[ct('tiles.expiringNote')]}
        trend={countTrend(expiringSoon)}
      />
      <KpiTile
        icon={<TriangleAlert size={20} />}
        tone="danger"
        value={formatCount(needsAction.count)}
        label={ct('tiles.needsAction')}
        notes={share(needsAction.percent)}
        trend={countTrend(needsAction)}
      />
      <KpiTile icon={<FileClock size={20} />} tone="info" value={formatCount(pendingUpdates.count)} label={ct('tiles.pending')} trend={countTrend(pendingUpdates)} />
      <KpiTile
        icon={<RefreshCw size={20} />}
        value={gap.averageDays === null ? rt('none') : ht('tiles.days', { count: gap.averageDays, formatted: formatOneDecimal(gap.averageDays) })}
        label={ct('tiles.renewal')}
        notes={[ct('tiles.renewalNote'), counted('tiles.renewals', gap.renewals)]}
        trend={gapTrend(gap)}
      />
    </section>
  )
}
