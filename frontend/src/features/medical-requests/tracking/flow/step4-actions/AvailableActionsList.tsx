import { ChevronRight, ExternalLink, Zap } from 'lucide-react'
import { Panel } from '../../../../../components/Panel.tsx'
import { appPaths } from '../../../../../routes/appRoute.ts'
import { formatMoment } from '../../../create/format.ts'
import { followLink } from '../../../list/followLink.ts'
import type { RelatedActions } from '../../types.ts'
import { ft, shortcutLabel } from '../flowText.ts'
import { actionPagePath, groupActions } from './relatedActions.ts'

type AvailableActionsListProps = { id: number; related: RelatedActions; current: string | null }

/** What this viewer can do now, as the server says. Each is an address: a form beside the list, or the action's own page. */
export function AvailableActionsList({ id, related, current }: AvailableActionsListProps) {
  const groups = groupActions(related.actions.filter((action) => shortcutLabel(action.code) !== null))
  return (
    <Panel title={ft('actions.available')} icon={<Zap size={18} aria-hidden="true" />}>
      {groups.length === 0 ? (
        <p className="hub__note">{ft('view.noActions')}</p>
      ) : (
        <nav className="track__action-groups" aria-label={ft('actions.available')}>
          {groups.map((group) => (
            <div key={group.key}>
              <h3 className="request-details__subheading">{ft(`actions.groups.${group.key}`)}</h3>
              <ul className="track__presets">
                {group.actions.map((action) => {
                  const label = shortcutLabel(action.code)
                  const page = actionPagePath(id, action)
                  const href = page ?? appPaths.trackRequest(id, 'actions', action.code)
                  if (!action.available) {
                    return (
                      <li key={action.code} className="track__preset track__preset--waiting">
                        <span className="hub__stack">
                          <span>{label}</span>
                          <span className="hub__muted">
                            {related.reminder?.nextAt ? ft('actions.reminder.next', { time: formatMoment(related.reminder.nextAt) }) : ft('actions.notNow')}
                          </span>
                        </span>
                      </li>
                    )
                  }
                  return (
                    <li key={action.code}>
                      <a
                        className={`track__preset${current === action.code ? ' track__preset--active' : ''}`}
                        href={href}
                        aria-current={current === action.code ? 'true' : undefined}
                        onClick={(event) => followLink(event, href)}
                      >
                        <span className="hub__stack">
                          <span>{label}</span>
                          {page ? <span className="hub__muted">{ft('actions.ownPage')}</span> : null}
                        </span>
                        {page ? <ExternalLink size={16} aria-hidden="true" /> : <ChevronRight size={16} aria-hidden="true" />}
                      </a>
                    </li>
                  )
                })}
              </ul>
            </div>
          ))}
        </nav>
      )}
    </Panel>
  )
}
