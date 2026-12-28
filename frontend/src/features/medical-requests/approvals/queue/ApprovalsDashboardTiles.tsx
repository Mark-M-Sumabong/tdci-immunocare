import { CheckCircle2, CircleAlert, Gauge, Hourglass, Timer, TrendingUp } from 'lucide-react'
import { KpiTile } from '../../../../components/data/KpiTile.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { formatCount } from '../../../../utils/format.ts'
import type { Kept } from '../../tracking/hub/useKept.ts'
import type { ApprovalsDashboard } from '../types.ts'
import { tileActive, tileQuery, type QueueQuery, type QueueTile } from './queueQuery.ts'
import { counted, durationText, qt, trendOf } from './queueText.ts'

type ApprovalsDashboardTilesProps = {
  dashboard: Kept<ApprovalsDashboard>
  /** The queue's own count when no filter is set: always current, while the tiles are kept for a minute. */
  pendingNow: number | null
  query: QueueQuery
  today: string
  onApply: (query: QueueQuery) => void
}

/**
 * The tiles (decision 10). Clicking one shows what it counts. Team SLA Status has no filter here: it is about requests
 * past their approval.
 */
export function ApprovalsDashboardTiles({ dashboard, pendingNow, query, today, onApply }: ApprovalsDashboardTilesProps) {
  const { value, busy, error, retry } = dashboard
  if (error) {
    return (
      <InfoCallout tone="danger" title={qt('tiles.loadFailed')} className="hub__tiles-failed">
        <p>{error}</p>
        <button type="button" className="button button--small" onClick={retry}>
          {qt('preview.retry')}
        </button>
      </InfoCallout>
    )
  }
  const figure = (count: number | null | undefined) => (count === undefined || count === null ? '—' : formatCount(count))
  const tile = (id: QueueTile) => ({
    label: qt(`tiles.${id}`),
    hint: qt('tiles.hint'),
    active: tileActive(id, query, today),
    onClick: () => onApply(tileQuery(id, today)),
  })
  const time = value?.approvalTime
  const sla = value?.teamSla

  return (
    <section className={`hub__tiles${busy ? ' hub__tiles--busy' : ''}`} aria-busy={busy} aria-label={value ? qt('tiles.label') : qt('tiles.loading')}>
      <KpiTile
        {...tile('pending')}
        icon={<Hourglass size={20} />}
        tone="warning"
        value={figure(pendingNow ?? value?.pending.count)}
        trend={value ? trendOf(value.pending.newRequests, value.pending.previous, 'dayStartNew') : undefined}
        notes={value && value.pending.changes > 0 ? [counted('tiles.changes', value.pending.changes)] : []}
      />
      <KpiTile
        {...tile('approvedToday')}
        icon={<CheckCircle2 size={20} />}
        tone="success"
        value={figure(value?.approvedToday.count)}
        trend={value ? trendOf(value.approvedToday.count, value.approvedToday.previous, 'previousDay') : undefined}
      />
      <KpiTile
        {...tile('escalated')}
        icon={<TrendingUp size={20} />}
        tone="danger"
        value={figure(value?.escalated.count)}
        trend={value ? trendOf(value.escalated.count, value.escalated.previous, 'dayStart') : undefined}
      />
      <KpiTile
        {...tile('approvalTime')}
        icon={<Timer size={20} />}
        value={time && time.minutes !== null ? durationText(time.minutes, time.minutesPerDay) : '—'}
        trend={time ? trendOf(time.minutes, time.previousMinutes, 'previousWeek', time) : undefined}
        notes={time ? [time.sample > 0 ? counted('tiles.sample', time.sample) : qt('tiles.noSample')] : []}
      />
      <KpiTile {...tile('urgent')} icon={<CircleAlert size={20} />} tone="danger" value={figure(value?.urgent)} notes={[qt('tiles.urgentNote')]} />
      {sla ? (
        <KpiTile
          label={qt('tiles.teamSla')}
          icon={<Gauge size={20} />}
          tone="info"
          value={sla.percent === null ? '—' : qt('tiles.slaValue', { percent: sla.percent })}
          notes={sla.running === 0 ? [qt('tiles.slaNone')] : [counted('tiles.slaNote', sla.running, { onTrack: formatCount(sla.onTrack) }), qt(`tiles.slaScope.${sla.scope === 'Team' ? 'Team' : 'All'}`)]}
        />
      ) : null}
    </section>
  )
}
