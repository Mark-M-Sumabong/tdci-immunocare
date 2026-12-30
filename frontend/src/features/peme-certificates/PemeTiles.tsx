import { CalendarClock, ClipboardCheck, ClipboardList, Hourglass, Stethoscope, TimerOff } from 'lucide-react'
import type { ReactNode } from 'react'
import { KpiTile, type KpiTileTone } from '../../components/data/KpiTile.tsx'
import { formatCount } from '../../utils/format.ts'
import { counted, pt } from './certificateText.ts'
import { isTileShown, PEME_TILES, type PemeQuery, type PemeTile } from './pemeQuery.ts'
import type { PemeCounts } from './types.ts'

type PemeTilesProps = {
  /** Null while loading. */
  counts: PemeCounts | null
  busy: boolean
  query: PemeQuery
  onApply: (tile: PemeTile) => void
}

const TILES: readonly { figure: keyof typeof PEME_TILES; icon: ReactNode; tone: KpiTileTone; note?: 'missed' | 'appointment' }[] = [
  { figure: 'open', icon: <ClipboardList size={20} />, tone: 'info' },
  { figure: 'approval', icon: <Hourglass size={20} />, tone: 'warning' },
  { figure: 'confirmation', icon: <CalendarClock size={20} />, tone: 'info', note: 'missed' },
  { figure: 'examination', icon: <Stethoscope size={20} />, tone: 'info', note: 'appointment' },
  { figure: 'review', icon: <ClipboardCheck size={20} />, tone: 'info' },
  { figure: 'late', icon: <TimerOff size={20} />, tone: 'danger' },
]

/** The six tiles (section 5.2). Each opens the list of the same PEMEs. */
export function PemeTiles({ counts, busy, query, onApply }: PemeTilesProps) {
  return (
    <section className={`hub__tiles${busy ? ' hub__tiles--busy' : ''}`} aria-busy={busy} aria-label={pt('requests.tiles.label')}>
      {TILES.map(({ figure, icon, tone, note }) => (
        <KpiTile
          key={figure}
          icon={icon}
          tone={tone}
          value={counts ? formatCount(counts[figure]) : pt('none')}
          label={pt(`requests.tiles.${figure}`)}
          notes={counts && note ? [counted(`requests.tiles.${note}`, counts[note])] : []}
          onClick={() => onApply(PEME_TILES[figure])}
          active={isTileShown(query, PEME_TILES[figure])}
          hint={pt('requests.tiles.hint')}
        />
      ))}
    </section>
  )
}
