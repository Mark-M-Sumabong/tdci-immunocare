import { CircleAlert, CircleCheck, Info, Lightbulb, TriangleAlert } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { costText, insightText } from '../costText.ts'
import type { CostInsight, CostInsightsData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

const ICONS: Record<CostInsight['tone'], typeof Info> = {
  success: CircleCheck,
  info: Info,
  warning: TriangleAlert,
  danger: CircleAlert,
}

/**
 * Cost Insights (C9): rule-based lines from the server, each a text key with safe parameters. The icon's shape and
 * colour follow the tone; the sentence itself says what it means.
 */
export function CostInsightsSection({ data, currency }: { data: CostInsightsData | null; currency: string }) {
  const items = data ? data.items.map((item) => ({ item, text: insightText(item, currency) })).filter(({ text }) => text !== '') : []
  return (
    <Panel title={costText('insights.title')} icon={<Lightbulb size={18} aria-hidden="true" />}>
      {!data ? (
        <SectionFailed />
      ) : items.length === 0 ? (
        <p className="cost-tab__muted">{costText('insights.empty')}</p>
      ) : (
        <ul className="cost-tab__insights" aria-label={costText('insights.label')}>
          {items.map(({ item, text }) => {
            const Icon = ICONS[item.tone] ?? Info
            return (
              <li key={item.key} className={`cost-tab__insight cost-tab__insight--${item.tone}`}>
                <Icon className="cost-tab__insight-icon" size={16} aria-hidden="true" />
                <span>{text}</span>
              </li>
            )
          })}
        </ul>
      )}
    </Panel>
  )
}
