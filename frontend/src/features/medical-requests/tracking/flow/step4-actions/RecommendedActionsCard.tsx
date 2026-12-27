import { ListTodo } from 'lucide-react'
import { Panel } from '../../../../../components/Panel.tsx'
import { appPaths } from '../../../../../routes/appRoute.ts'
import { followLink } from '../../../list/followLink.ts'
import type { Recommendation } from '../../types.ts'
import { ft, recommendationText, shortcutLabel } from '../flowText.ts'

/** Next Recommended Actions: rule-based, each with its action or the tab that shows it. One for someone else has neither. */
export function RecommendedActionsCard({ id, items }: { id: number; items: readonly Recommendation[] }) {
  const lines = items.flatMap((item) => {
    const text = recommendationText(item.key)
    if (text === null) {
      return []
    }
    const action = item.action ? shortcutLabel(item.action) : null
    const link =
      item.action && action
        ? { label: action, href: appPaths.trackRequest(id, 'actions', item.action) }
        : item.tab
          ? { label: ft(`details.tabs.${item.tab}`), href: appPaths.trackRequest(id, 'details', item.tab) }
          : null
    return [{ key: item.key, text, link }]
  })
  return (
    <Panel title={ft('actions.recommended')} icon={<ListTodo size={18} aria-hidden="true" />}>
      {lines.length === 0 ? (
        <p className="hub__note">{ft('actions.noRecommended')}</p>
      ) : (
        <ol className="hub__preview-list hub__preview-list--stacked">
          {lines.map(({ key, text, link }) => (
            <li key={key}>
              <span className="hub__stack">
                <span>{text}</span>
                {link ? (
                  <a href={link.href} onClick={(event) => followLink(event, link.href)}>
                    {link.label}
                  </a>
                ) : null}
              </span>
            </li>
          ))}
        </ol>
      )}
    </Panel>
  )
}
