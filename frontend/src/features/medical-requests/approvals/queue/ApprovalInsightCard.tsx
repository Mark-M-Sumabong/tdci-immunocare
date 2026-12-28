import { Lightbulb } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import type { ApprovalSummary } from '../types.ts'
import { checkDetail, checkLabel, qt, suggestionBadges } from './queueText.ts'

/** The suggested decision, its risk and its reasons. Only a suggestion: nothing is chosen or confirmed from it. */
export function ApprovalInsightCard({ summary }: { summary: ApprovalSummary }) {
  const { suggestion, checks } = summary
  return (
    <Panel title={qt('insight.title')} icon={<Lightbulb size={18} aria-hidden="true" />}>
      <div className="approvals-insight">
        <p className="approvals-insight__badges">
          {suggestionBadges(suggestion).map((badge) => (
            <StatusBadge key={badge.label} {...badge} />
          ))}
        </p>
        {suggestion.reasons.length === 0 ? (
          <p>{qt('insight.allPassed')}</p>
        ) : (
          <>
            <p>{qt('insight.reasons')}</p>
            <ul>
              {suggestion.reasons.map((key) => {
                const check = checks.find((candidate) => candidate.key === key)
                return (
                  <li key={key}>
                    <strong>{checkLabel(key)}</strong>
                    {check ? `: ${checkDetail(check)}` : null}
                  </li>
                )
              })}
            </ul>
          </>
        )}
        <p className="hub__muted hub__note">{qt('insight.note')}</p>
      </div>
    </Panel>
  )
}
