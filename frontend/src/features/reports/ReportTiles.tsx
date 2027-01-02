import { CircleCheckBig, FolderOpen, HeartPulse, Send } from 'lucide-react'
import { KpiTile } from '../../components/data/KpiTile.tsx'
import { formatCount } from '../../utils/format.ts'
import { countTrend, monthsText, monthText, percentText, percentTrend, rt } from './reportText.ts'
import type { ReportReadiness, ReportVolume } from './types.ts'

type ReportTilesProps = {
  /** Null while loading or after a failure, which the section below explains. */
  volume: ReportVolume | null
  readiness: ReportReadiness | null
  busy: boolean
}

/** The period's totals, each with its change on the period before. */
export function ReportTiles({ volume, readiness, busy }: ReportTilesProps) {
  const counted = (what: 'submitted' | 'completed') => {
    const { previousFrom, previousTo } = volume?.period ?? {}
    return {
      label: rt(`counts.${what}`),
      value: volume ? formatCount(volume.totals[what]) : rt('none'),
      trend:
        volume?.previous && previousFrom && previousTo
          ? countTrend(volume.totals[what], volume.previous[what], monthsText({ from: previousFrom, to: previousTo }))
          : undefined,
    }
  }
  const ready = readiness?.readyPercent ?? null
  const readyBefore = readiness?.previousReadyPercent ?? null
  const before = readiness?.period.previousTo
  return (
    <section className={`hub__tiles reports__tiles${busy ? ' hub__tiles--busy' : ''}`} aria-busy={busy} aria-label={rt('tiles.label')}>
      <KpiTile {...counted('submitted')} icon={<Send size={20} />} tone="info" />
      <KpiTile {...counted('completed')} icon={<CircleCheckBig size={20} />} tone="success" />
      <KpiTile
        label={rt('tiles.openNow')}
        value={volume ? formatCount(volume.openNow) : rt('none')}
        notes={[rt('tiles.openNowNote')]}
        icon={<FolderOpen size={20} />}
      />
      <KpiTile
        label={rt('tiles.readyCrew')}
        value={ready === null ? rt('none') : percentText(ready)}
        trend={ready !== null && readyBefore !== null && before ? percentTrend(ready, readyBefore, monthText(before)) : undefined}
        notes={readiness ? [rt('tiles.readyCrewNote', { month: monthText(readiness.period.to), target: percentText(readiness.targetPercent) })] : []}
        icon={<HeartPulse size={20} />}
        tone="info"
      />
    </section>
  )
}
