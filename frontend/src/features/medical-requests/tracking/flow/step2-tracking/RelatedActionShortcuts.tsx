import { ChevronRight, Link2, Zap } from 'lucide-react'
import { StatusBadge } from '../../../../../components/feedback/StatusBadge.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { appPaths } from '../../../../../routes/appRoute.ts'
import { followLink } from '../../../list/followLink.ts'
import { statusTone } from '../../../statusConfig.ts'
import { hubStatusLabel } from '../../hub/hubText.ts'
import type { TrackingLink } from '../../types.ts'
import { ft, relationLabel, shortcutLabel } from '../flowText.ts'

/** What this viewer can do now, as the server says. Each opens step 4 with that action chosen. */
export function RelatedActionShortcuts({ id, shortcuts }: { id: number; shortcuts: readonly string[] }) {
  const shown = shortcuts.flatMap((code) => {
    const label = shortcutLabel(code)
    return label ? [{ code, label, href: appPaths.trackRequest(id, 'actions', code) }] : []
  })
  return (
    <Panel title={ft('view.actions')} icon={<Zap size={18} aria-hidden="true" />}>
      {shown.length === 0 ? (
        <p className="hub__note">{ft('view.noActions')}</p>
      ) : (
        <nav aria-label={ft('view.actionsLabel')}>
          <p className="hub__muted hub__note track__hint">{ft('view.actionsHint')}</p>
          <ul className="track__shortcuts">
            {shown.map(({ code, label, href }) => (
              <li key={code}>
                <a className="button" href={href} onClick={(event) => followLink(event, href)}>
                  {label}
                  <ChevronRight size={16} aria-hidden="true" />
                </a>
              </li>
            ))}
          </ul>
        </nav>
      )}
    </Panel>
  )
}

/** Links to other requests the viewer can open too, by number only; without one the card is left out. */
export function LinkedRequestsCard({ links }: { links: readonly TrackingLink[] }) {
  if (links.length === 0) {
    return null
  }
  return (
    <Panel title={ft('view.links')} icon={<Link2 size={18} aria-hidden="true" />}>
      <ul className="hub__preview-list">
        {links.map((link) => {
          const href = appPaths.trackRequest(link.requestId)
          return (
            <li key={link.linkId}>
              <span className="hub__stack">
                <span>
                  {relationLabel(link.relation)}{' '}
                  <a href={href} onClick={(event) => followLink(event, href)}>
                    {link.requestNumber}
                  </a>
                </span>
                <span className="hub__muted">{link.serviceType}</span>
              </span>
              {link.status === 'Draft' ? null : <StatusBadge label={hubStatusLabel(link.status)} tone={statusTone(link.status)} />}
            </li>
          )
        })}
      </ul>
    </Panel>
  )
}
