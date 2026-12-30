import { BadgeCheck, CalendarClock, HeartPulse, Ship, TriangleAlert, UsersRound } from 'lucide-react'
import { KpiTile } from '../../components/data/KpiTile.tsx'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { formatCount, formatDate } from '../../utils/format.ts'
import type { Kept } from '../medical-requests/tracking/hub/useKept.ts'
import type { WorkforcePreset, WorkforceSummary } from './types.ts'
import { hasFilters, type WorkforceQuery } from './workforceQuery.ts'
import { counted, percentText, wt } from './workforceText.ts'

type WorkforceTilesProps = {
  summary: Kept<WorkforceSummary>
  query: WorkforceQuery
  /** '' shows everyone. */
  onApply: (preset: WorkforcePreset | '') => void
  onShowOverdue: () => void
}

/** The six tiles (section 5). Each opens the list of the same people. */
export function WorkforceTiles({ summary, query, onApply, onShowOverdue }: WorkforceTilesProps) {
  const { value, busy, error, retry } = summary
  if (error) {
    return (
      <InfoCallout tone="danger" title={wt('tiles.loadFailed')} className="hub__tiles-failed">
        <p>{error}</p>
        <button type="button" className="button button--small" onClick={retry}>
          {wt('retry')}
        </button>
      </InfoCallout>
    )
  }
  const count = (figure: number | undefined) => (figure === undefined ? wt('none') : formatCount(figure))
  // A vessel's row narrows the Joining tile's people, so the tile itself isn't what is applied then.
  const tile = (preset: WorkforcePreset) => ({
    label: wt(`tiles.${preset}`),
    onClick: () => onApply(preset),
    active: query.preset === preset && query.joiningVesselId === null,
    hint: wt('tiles.hint'),
  })
  const share = (key: string, percent: number | null | undefined) => (percent === null || percent === undefined ? [] : [wt(key, { percent: percentText(percent) })])
  return (
    <>
      <section className={`hub__tiles${busy ? ' hub__tiles--busy' : ''}`} aria-busy={busy} aria-label={value ? wt('tiles.label') : wt('tiles.loading')}>
        <KpiTile
          icon={<UsersRound size={20} />}
          value={count(value?.crew)}
          label={wt('tiles.crew')}
          onClick={() => onApply('')}
          active={!hasFilters(query)}
          hint={wt('tiles.hintAll')}
        />
        <KpiTile
          {...tile('ready-now')}
          icon={<HeartPulse size={20} />}
          tone="success"
          value={count(value?.readyNow.count)}
          notes={share('tiles.ofCrew', value?.readyNow.percent)}
        />
        <KpiTile {...tile('joining-soon')} icon={<Ship size={20} />} tone="info" value={count(value?.joiningSoon)} />
        <KpiTile
          {...tile('ready-to-join')}
          icon={<BadgeCheck size={20} />}
          tone="success"
          value={count(value?.readyToJoin.count)}
          notes={share('tiles.ofJoining', value?.readyToJoin.percent)}
        />
        <KpiTile
          {...tile('needs-attention')}
          icon={<TriangleAlert size={20} />}
          tone="danger"
          value={count(value?.needsAttention)}
          notes={[wt('tiles.attentionNote')]}
        />
        <KpiTile
          {...tile('expiring-soon')}
          icon={<CalendarClock size={20} />}
          tone="warning"
          value={count(value?.expiringSoon)}
          notes={[wt('tiles.expiringNote')]}
        />
      </section>
      {value ? (
        <p className="hub__muted workforce__as-of">
          {wt('tiles.asOf', { today: formatDate(value.today) })}
          {value.marginDays > 0 ? ` ${counted('tiles.margin', value.marginDays)}` : null}
        </p>
      ) : null}
      {value && value.overdue > 0 ? (
        <InfoCallout tone="warning" className="workforce__overdue">
          <p>
            {counted('tiles.overdue', value.overdue)}{' '}
            <button type="button" className="workforce__link" onClick={onShowOverdue}>
              {wt('tiles.showOverdue')}
            </button>
          </p>
        </InfoCallout>
      ) : null}
    </>
  )
}
