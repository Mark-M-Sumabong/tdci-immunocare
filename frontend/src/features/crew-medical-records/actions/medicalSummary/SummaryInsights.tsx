import { AlertTriangle, CheckCircle2, Info, type LucideIcon } from 'lucide-react'
import type { SummaryInsight } from './types.ts'
import { st, summaryInsightText } from './summaryText.ts'

const LEVELS: Record<string, { icon: LucideIcon; tone: string }> = {
  ok: { icon: CheckCircle2, tone: 'positive' },
  attention: { icon: AlertTriangle, tone: 'warning' },
}

/** The server's fixed rules over the record, in words. */
export function SummaryInsights({ insights }: { insights: readonly SummaryInsight[] }) {
  if (insights.length === 0) return <p className="hub__muted">{st('noInsights')}</p>
  return (
    <ul className="records__insights">
      {insights.map((insight, index) => {
        const said = summaryInsightText(insight)
        const { icon: Icon, tone } = LEVELS[insight.level] ?? { icon: Info, tone: 'info' }
        return said ? (
          <li key={index} className={`records__insight records__insight--${tone}`}>
            <Icon size={16} aria-hidden="true" />
            <span>{said}</span>
          </li>
        ) : null
      })}
    </ul>
  )
}
