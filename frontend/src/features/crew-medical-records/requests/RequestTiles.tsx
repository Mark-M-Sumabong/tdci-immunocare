import { CalendarX2, FolderOpen, UserRound } from 'lucide-react'
import { KpiTile } from '../../../components/data/KpiTile.tsx'
import { formatCount } from '../../../utils/format.ts'
import { rt } from '../hub/recordsText.ts'
import { showView, writeRequestQuery, type RequestQuery } from './requestQuery.ts'
import { qt } from './requestText.ts'
import type { RecordRequestOptions } from './types.ts'

type RequestTilesProps = { counts: RecordRequestOptions['counts'] | null; busy: boolean; query: RequestQuery; onShow: (query: RequestQuery) => void }

/** The three counts (D4). Each opens the rows it counted, so the tile and its list agree. */
export function RequestTiles({ counts, busy, query, onShow }: RequestTilesProps) {
  const figure = (value: number | undefined) => (value === undefined ? rt('none') : formatCount(value))
  const tile = (shown: RequestQuery) => ({
    onClick: () => onShow(shown),
    active: writeRequestQuery({ ...query, page: 1, markedId: null }) === writeRequestQuery(shown),
    hint: qt('tiles.hint'),
  })
  return (
    <section className={`hub__tiles${busy ? ' hub__tiles--busy' : ''}`} aria-busy={busy} aria-label={qt('tiles.label')}>
      <KpiTile {...tile(showView('mine'))} icon={<UserRound size={20} />} tone="info" value={figure(counts?.mine)} label={qt('tiles.mine')} notes={[qt('tiles.mineNote')]} />
      <KpiTile {...tile(showView('open'))} icon={<FolderOpen size={20} />} value={figure(counts?.open)} label={qt('tiles.open')} notes={[qt('tiles.openNote')]} />
      <KpiTile {...tile(showView('open', true))} icon={<CalendarX2 size={20} />} tone="danger" value={figure(counts?.overdue)} label={qt('tiles.overdue')} notes={[qt('tiles.overdueNote')]} />
    </section>
  )
}
