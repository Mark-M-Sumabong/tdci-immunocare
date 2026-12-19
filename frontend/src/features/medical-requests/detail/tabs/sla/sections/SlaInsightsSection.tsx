import { CircleAlert, CircleCheck, Info, Lightbulb, TriangleAlert } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { insightText, slaText } from '../slaText.ts'
import type { SlaInsight, SlaInsightsData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

const ICONS: Record<SlaInsight['tone'], typeof Info> = {
  success: CircleCheck,
  info: Info,
  warning: TriangleAlert,
  danger: CircleAlert,
}

/**
 * SLA Insights (S7): up to four rule-based lines, most important first. Each is a text key with safe parameters; the
 * icon's shape and colour follow the tone, and the sentence itself says what it means.
 */
export function SlaInsightsSection({ data }: { data: SlaInsightsData | null }) {
  const items = data ? data.items.map((item) => ({ item, text: insightText(item) })).filter(({ text }) => text !== '') : []
  return (
    <Panel title={slaText('insights.title')} icon={<Lightbulb size={18} aria-hidden="true" />}>
      {!data ? (
        <SectionFailed />
      ) : items.length === 0 ? (
        <p className="sla-tab__muted">{slaText('insights.empty')}</p>
      ) : (
        <ul className="sla-tab__insights" aria-label={slaText('insights.label')}>
          {items.map(({ item, text }) => {
            const Icon = ICONS[item.tone] ?? Info
            return (
              <li key={item.key} className={`sla-tab__insight sla-tab__insight--${item.tone}`}>
                <Icon className="sla-tab__insight-icon" size={16} aria-hidden="true" />
                <span>{text}</span>
              </li>
            )
          })}
        </ul>
      )}
    </Panel>
  )
}
