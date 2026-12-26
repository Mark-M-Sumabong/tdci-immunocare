import { CalendarCheck, CheckCircle2, ClipboardList, LoaderCircle, Timer, TriangleAlert } from 'lucide-react'
import { KpiTile } from '../../../../components/data/KpiTile.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { formatCount } from '../../../../utils/format.ts'
import { formatDate } from '../../create/format.ts'
import type { RequestDashboard } from '../types.ts'
import type { HubStatus } from './hubQuery.ts'
import { counted, ht, totalTrend, turnaroundText } from './hubText.ts'
import type { Kept } from './useKept.ts'

type DashboardTilesProps = {
  dashboard: Kept<RequestDashboard>
  /** The status filter now; '' is every request. */
  status: HubStatus | ''
  onApply: (status: HubStatus | '') => void
}

/**
 * The tiles of the tab's scope and dates (decision 4). Clicking one applies its filter, so the table shows the same
 * number; Average Turnaround opens the completed requests it is taken from.
 */
export function DashboardTiles({ dashboard, status, onApply }: DashboardTilesProps) {
  const { value, busy, error, retry } = dashboard
  if (error) {
    return (
      <InfoCallout tone="danger" title={ht('tiles.loadFailed')} className="hub__tiles-failed">
        <p>{error}</p>
        <button type="button" className="button button--small" onClick={retry}>
          {ht('table.retry')}
        </button>
      </InfoCallout>
    )
  }
  const none = ht('tiles.none')
  const figure = (count: number | undefined) => (count === undefined ? none : formatCount(count))
  const tile = (filter: HubStatus | '') => ({ onClick: () => onApply(filter), active: status === filter, hint: ht('tiles.hint') })
  const trend = value ? totalTrend(value.total) : null

  return (
    <section
      className={`hub__tiles${busy ? ' hub__tiles--busy' : ''}`}
      aria-busy={busy}
      aria-label={value ? ht('tiles.label', { from: formatDate(value.from), to: formatDate(value.to) }) : ht('tiles.loading')}
    >
      <KpiTile
        {...tile('')}
        icon={<ClipboardList size={20} />}
        value={figure(value?.total.count)}
        label={ht('tiles.total')}
        trend={trend ?? undefined}
        notes={value ? [...(trend ? [] : [ht('tiles.noTrend')]), ...(value.closed > 0 ? [counted('tiles.closed', value.closed)] : [])] : []}
      />
      <KpiTile {...tile('in-progress')} icon={<LoaderCircle size={20} />} tone="info" value={figure(value?.inProgress)} label={ht('tiles.inProgress')} />
      <KpiTile {...tile('Completed')} icon={<CheckCircle2 size={20} />} tone="success" value={figure(value?.completed)} label={ht('tiles.completed')} />
      <KpiTile {...tile('Scheduled')} icon={<CalendarCheck size={20} />} tone="info" value={figure(value?.scheduled)} label={ht('tiles.scheduled')} />
      <KpiTile {...tile('with-issues')} icon={<TriangleAlert size={20} />} tone="danger" value={figure(value?.withIssues)} label={ht('tiles.withIssues')} />
      <KpiTile
        icon={<Timer size={20} />}
        tone="neutral"
        value={value ? turnaroundText(value.turnaround) : none}
        label={ht('tiles.turnaround')}
        notes={value ? [value.turnaround.sample > 0 ? counted('tiles.sample', value.turnaround.sample) : ht('tiles.noSample')] : []}
        hint={ht('tiles.hint')}
        onClick={() => onApply('Completed')}
      />
    </section>
  )
}
