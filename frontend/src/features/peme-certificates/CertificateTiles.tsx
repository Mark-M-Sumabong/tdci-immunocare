import { CalendarClock, CalendarDays, CalendarX2, CircleHelp, Hourglass, RefreshCw } from 'lucide-react'
import type { ReactNode } from 'react'
import { KpiTile, type KpiTileTone } from '../../components/data/KpiTile.tsx'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { formatCount, formatDate } from '../../utils/format.ts'
import type { Kept } from '../medical-requests/tracking/hub/useKept.ts'
import { isNarrowed, type CertificateQuery } from './certificateQuery.ts'
import { counted, pt } from './certificateText.ts'
import type { CertificatePreset, CertificateSummary } from './types.ts'

type CertificateTilesProps = {
  summary: Kept<CertificateSummary>
  query: CertificateQuery
  onApply: (preset: CertificatePreset) => void
}

const TILES: readonly { preset: CertificatePreset; figure: 'toRenew' | 'expired' | 'expiring' | 'next' | 'renewing' | 'missing'; icon: ReactNode; tone: KpiTileTone }[] = [
  { preset: 'to-renew', figure: 'toRenew', icon: <RefreshCw size={20} />, tone: 'danger' },
  { preset: 'expired', figure: 'expired', icon: <CalendarX2 size={20} />, tone: 'danger' },
  { preset: 'expiring', figure: 'expiring', icon: <CalendarClock size={20} />, tone: 'warning' },
  { preset: 'next', figure: 'next', icon: <CalendarDays size={20} />, tone: 'info' },
  { preset: 'renewing', figure: 'renewing', icon: <Hourglass size={20} />, tone: 'info' },
  { preset: 'missing', figure: 'missing', icon: <CircleHelp size={20} />, tone: 'danger' },
]

/** The six tiles (section 5.1). Each opens the list of the same certificates. */
export function CertificateTiles({ summary, query, onApply }: CertificateTilesProps) {
  const { value, busy, error, retry } = summary
  if (error) {
    return (
      <InfoCallout tone="danger" title={pt('tiles.loadFailed')} className="hub__tiles-failed">
        <p>{error}</p>
        <button type="button" className="button button--small" onClick={retry}>
          {pt('retry')}
        </button>
      </InfoCallout>
    )
  }
  return (
    <>
      <section className={`hub__tiles${busy ? ' hub__tiles--busy' : ''}`} aria-busy={busy} aria-label={pt(value ? 'tiles.label' : 'tiles.loading')}>
        {TILES.map(({ preset, figure, icon, tone }) => (
          <KpiTile
            key={preset}
            icon={icon}
            tone={tone}
            value={value ? formatCount(value[figure].certificates) : pt('none')}
            label={pt(`tiles.${preset}`)}
            notes={value ? [counted('tiles.crew', value[figure].crew)] : []}
            onClick={() => onApply(preset)}
            active={query.preset === preset && !isNarrowed(query)}
            hint={pt('tiles.hint')}
          />
        ))}
      </section>
      {value ? (
        <p className="hub__muted workforce__as-of">
          {pt('tiles.toRenewIs')} {pt('tiles.asOf', { today: formatDate(value.today) })}
        </p>
      ) : null}
    </>
  )
}
