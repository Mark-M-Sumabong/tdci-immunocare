import { CalendarCheck, FileClock, Hospital, TriangleAlert } from 'lucide-react'
import { KpiTile } from '../../components/data/KpiTile.tsx'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { formatCount } from '../../utils/format.ts'
import type { Kept } from '../medical-requests/tracking/hub/useKept.ts'
import type { ClinicQuery } from './clinicQuery.ts'
import { counted, ct, percentText } from './clinicText.ts'
import type { ClinicPreset, ClinicTilesData } from './types.ts'

type ClinicTilesProps = {
  summary: Kept<ClinicTilesData>
  query: ClinicQuery
  onApply: (preset: ClinicPreset) => void
}

/** The four tiles (section 5.1). Each opens the clinics it counts; Booked counts appointments, and opens the clinics that have them. */
export function ClinicTiles({ summary: { value, busy, error, retry }, query, onApply }: ClinicTilesProps) {
  if (error) {
    return (
      <InfoCallout tone="danger" title={ct('tiles.loadFailed')} className="hub__tiles-failed">
        <p>{error}</p>
        <button type="button" className="button button--small" onClick={retry}>
          {ct('retry')}
        </button>
      </InfoCallout>
    )
  }
  const count = (figure: number | undefined) => (figure === undefined ? ct('none') : formatCount(figure))
  const tile = (preset: ClinicPreset) => ({
    label: ct(`tiles.${preset}`),
    onClick: () => onApply(preset),
    active: query.preset === preset,
    hint: ct('tiles.hint'),
  })
  return (
    <section className={`hub__tiles${busy ? ' hub__tiles--busy' : ''}`} aria-busy={busy} aria-label={value ? ct('tiles.label') : ct('tiles.loading')}>
      <KpiTile
        {...tile('active')}
        icon={<Hospital size={20} />}
        tone="success"
        value={count(value?.active)}
        notes={value ? [counted('tiles.ofAll', value.total)] : []}
      />
      <KpiTile
        {...tile('booked')}
        icon={<CalendarCheck size={20} />}
        tone="info"
        value={count(value?.booked)}
        notes={
          value
            ? [
                counted('tiles.atClinics', value.bookedClinics),
                ...(value.bookedPercent === null ? [] : [ct('tiles.ofCapacity', { percent: percentText(value.bookedPercent) })]),
              ]
            : []
        }
      />
      <KpiTile {...tile('needs-attention')} icon={<TriangleAlert size={20} />} tone="danger" value={count(value?.needsAttention)} />
      <KpiTile {...tile('contract-expiring')} icon={<FileClock size={20} />} tone="warning" value={count(value?.contractsExpiring)} notes={[ct('tiles.expiringNote')]} />
    </section>
  )
}
