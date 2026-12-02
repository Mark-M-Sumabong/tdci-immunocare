import { Check, Lightbulb, ShieldCheck, TrendingUp, TriangleExclamationPoint, type LucideIcon } from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import type { DashboardInsight, InsightKind } from './dashboardInsights.ts'
import './AiInsights.css'

const kindIcon: Record<InsightKind, LucideIcon> = {
  positive: Check,
  warning: TriangleExclamationPoint,
  trend: TrendingUp,
  suggestion: Lightbulb,
  info: ShieldCheck,
}

type AiInsightsProps = {
  insights: DashboardInsight[]
  className?: string
}

/** "ImmunoCare AI Insights": short findings and suggestions about the figures on the dashboard. */
export function AiInsights({ insights, className }: AiInsightsProps) {
  return (
    <Panel
      title="ImmunoCare AI Insights"
      icon={
        <span className="ai-badge" aria-hidden="true">
          AI
        </span>
      }
      className={`panel--ai${className ? ` ${className}` : ''}`}
    >
      {insights.length === 0 ? (
        <p className="insights__empty">No insights for this period.</p>
      ) : (
        <ul className="insights">
          {insights.map((insight) => {
            const Icon = kindIcon[insight.kind]
            return (
              <li key={insight.id} className={`insight insight--${insight.kind}`}>
                <Icon className="insight__icon" size={18} aria-hidden="true" />
                <span>
                  <span className="insight__text">{insight.text}</span>
                  {insight.detail && <span className="insight__detail">{insight.detail}</span>}
                </span>
              </li>
            )
          })}
        </ul>
      )}
    </Panel>
  )
}
