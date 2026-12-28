import { Lightbulb } from 'lucide-react'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import type { ApprovalCheck } from '../types.ts'
import { clt, recommendations } from './clarificationText.ts'

/** What could be asked about, from the approval checklist's fixed rules. Nothing is chosen or sent from it. */
export function ClarificationRecommendationCard({ checks }: { checks: readonly ApprovalCheck[] }) {
  const items = recommendations(checks)
  return (
    <Panel title={clt('recommendation.title')} icon={<Lightbulb size={18} aria-hidden="true" />}>
      <p>
        <StatusBadge label={clt('recommendation.suggested')} tone="info" />
      </p>
      {items.length === 0 ? (
        <p>{clt('recommendation.none')}</p>
      ) : (
        <ul className="clarification-recommendations">
          {items.map((item) => (
            <li key={item.key}>
              <strong>{item.text}</strong>
              <span className="hub__muted"> · {item.detail}</span>
            </li>
          ))}
        </ul>
      )}
      <p className="hub__muted hub__note">{clt('recommendation.note')}</p>
    </Panel>
  )
}
