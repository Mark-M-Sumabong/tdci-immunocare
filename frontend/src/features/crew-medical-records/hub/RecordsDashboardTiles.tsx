import { BadgeCheck, CalendarClock, FileClock, FolderHeart, HeartPulse, RefreshCw } from 'lucide-react'
import { KpiTile } from '../../../components/data/KpiTile.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { formatCount, formatDate, formatOneDecimal } from '../../../utils/format.ts'
import type { Kept } from '../../medical-requests/tracking/hub/useKept.ts'
import type { RecordPreset, RecordsDashboard } from '../types.ts'
import { hasFilters, type RecordsQuery } from './recordsQuery.ts'
import { counted, countTrend, gapTrend, ht, percentText, rateTrend, rt } from './recordsText.ts'

type RecordsDashboardTilesProps = {
  dashboard: Kept<RecordsDashboard>
  query: RecordsQuery
  /** '' shows everyone. */
  onApply: (preset: RecordPreset | '') => void
}

/** The six tiles (decision 10): today's figures, equal to the rows their filter shows, each with its trend. */
export function RecordsDashboardTiles({ dashboard, query, onApply }: RecordsDashboardTilesProps) {
  const { value, busy, error, retry } = dashboard
  if (error) {
    return (
      <InfoCallout tone="danger" title={ht('tiles.loadFailed')} className="hub__tiles-failed">
        <p>{error}</p>
        <button type="button" className="button button--small" onClick={retry}>
          {rt('retry')}
        </button>
      </InfoCallout>
    )
  }
  const count = (figure: number | undefined) => (figure === undefined ? rt('none') : formatCount(figure))
  const tile = (preset: RecordPreset) => ({ onClick: () => onApply(preset), active: query.preset === preset, hint: ht('tiles.hint') })
  const share = (percent: number | null | undefined) => (percent === null || percent === undefined ? [] : [ht('tiles.ofCrew', { percent: formatOneDecimal(percent) })])
  const gap = value?.renewalGap
  return (
    <>
      <section className={`hub__tiles${busy ? ' hub__tiles--busy' : ''}`} aria-busy={busy} aria-label={value ? ht('tiles.label') : ht('tiles.loading')}>
        <KpiTile
          icon={<FolderHeart size={20} />}
          value={count(value?.totalCrew)}
          label={ht('tiles.total')}
          notes={value ? [ht('tiles.withRecord', { formatted: formatCount(value.withRecord.count) })] : []}
          trend={value ? countTrend(value.withRecord) : undefined}
          onClick={() => onApply('')}
          active={!hasFilters(query)}
          hint={ht('tiles.hintAll')}
        />
        <KpiTile
          {...tile('valid-clearances')}
          icon={<BadgeCheck size={20} />}
          tone="success"
          value={count(value?.validClearances.count)}
          label={ht('tiles.validClearances')}
          notes={share(value?.validClearances.percent)}
          trend={value ? countTrend(value.validClearances) : undefined}
        />
        <KpiTile
          {...tile('expiring-soon')}
          icon={<CalendarClock size={20} />}
          tone="warning"
          value={count(value?.expiringSoon.count)}
          label={ht('tiles.expiringSoon')}
          notes={[ht('tiles.expiringNote')]}
          trend={value ? countTrend(value.expiringSoon) : undefined}
        />
        <KpiTile
          {...tile('pending-updates')}
          hint={ht('tiles.pendingHint')}
          icon={<FileClock size={20} />}
          tone="info"
          value={count(value?.pendingUpdates.count)}
          label={ht('tiles.pendingUpdates')}
          trend={value ? countTrend(value.pendingUpdates) : undefined}
        />
        <KpiTile
          {...tile('fit-to-work')}
          icon={<HeartPulse size={20} />}
          tone="success"
          value={value ? percentText(value.fitToWork.percent) : rt('none')}
          label={ht('tiles.fitToWork')}
          notes={value ? [ht('tiles.countOfCrew', { count: formatCount(value.fitToWork.count), total: formatCount(value.totalCrew) })] : []}
          trend={value ? rateTrend(value.fitToWork) : undefined}
        />
        <KpiTile
          icon={<RefreshCw size={20} />}
          value={!gap || gap.averageDays === null ? rt('none') : ht('tiles.days', { count: gap.averageDays, formatted: formatOneDecimal(gap.averageDays) })}
          label={ht('tiles.renewalGap')}
          notes={gap ? [counted('tiles.renewals', gap.renewals)] : []}
          trend={gap ? gapTrend(gap) : undefined}
        />
      </section>
      {value ? (
        <p className="hub__muted records__as-of">
          {ht('tiles.asOf', { today: formatDate(value.today), to: formatDate(value.to), previous: formatDate(value.previousTo) })}
        </p>
      ) : null}
    </>
  )
}
