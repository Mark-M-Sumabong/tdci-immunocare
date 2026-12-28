import { CheckCircle2, CircleX, Hourglass, MessageCircleQuestionMark, Reply, UsersRound } from 'lucide-react'
import { KpiTile } from '../../../../components/data/KpiTile.tsx'
import { formatCount } from '../../../../utils/format.ts'
import { isClarificationTab, type PageTab } from './clarificationsQuery.ts'
import { clt } from './clarificationText.ts'

const TILES = [
  { id: 'all', icon: UsersRound, tone: 'neutral' },
  { id: 'pending', icon: Hourglass, tone: 'warning' },
  { id: 'clarification', icon: MessageCircleQuestionMark, tone: 'info' },
  { id: 'pending-response', icon: Reply, tone: 'warning' },
  { id: 'approved', icon: CheckCircle2, tone: 'success' },
  { id: 'rejected', icon: CircleX, tone: 'danger' },
] as const

type ClarificationTilesProps = {
  active: PageTab
  counts: Record<PageTab | 'all', number | undefined>
  busy: boolean
  queue: boolean
  /** The queue's counts couldn't be read: its tiles show a dash, and this says why. */
  queueFailed: boolean
  onOpen: (tab: PageTab | 'all') => void
}

/** The same counts as the tabs, and the total. The open list's tile is highlighted. */
export function ClarificationTiles({ active, counts, busy, queue, queueFailed, onOpen }: ClarificationTilesProps) {
  return (
    <>
      <section className={`hub__tiles${busy ? ' hub__tiles--busy' : ''}`} aria-busy={busy} aria-label={clt(busy ? 'tiles.loading' : 'tiles.label')}>
        {TILES.filter(({ id }) => queue || isClarificationTab(id)).map(({ id, icon: Icon, tone }) => {
          const count = counts[id]
          return (
            <KpiTile
              key={id}
              icon={<Icon size={20} />}
              tone={tone}
              label={clt(`tabs.${id}`)}
              value={count === undefined ? '—' : formatCount(count)}
              hint={clt(isClarificationTab(id) ? 'tiles.here' : 'tiles.queue')}
              active={id === active}
              onClick={() => onOpen(id)}
            />
          )
        })}
      </section>
      {queueFailed ? <p className="hub__problem">{clt('tiles.failed')}</p> : null}
    </>
  )
}
