import { AlertTriangle, CheckCircle2, Info, Lightbulb, XCircle, type LucideIcon } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import type { RecordsDashboard } from '../types.ts'
import type { RecordsQuery } from './recordsQuery.ts'
import { ht, insightText } from './recordsText.ts'

type Figure = Partial<Pick<RecordsQuery, 'preset' | 'compliance'>>

const ICONS: Record<string, LucideIcon> = { positive: CheckCircle2, warning: AlertTriangle, critical: XCircle }
/** The filter that shows the crew an insight counts. */
const SHOWS: Record<string, Figure> = {
  'expiring-soon': { preset: 'expiring-soon' },
  'pending-updates': { preset: 'pending-updates' },
  'non-compliant': { compliance: 'non-compliant' },
}

/** The server's fixed rules over the same figures, in words. */
export function RecordsInsightsCard({ dashboard, onShow }: { dashboard: RecordsDashboard; onShow: (figure: Figure) => void }) {
  return (
    <Panel title={ht('insights.title')} icon={<Lightbulb size={18} aria-hidden="true" />}>
      {dashboard.insights.length === 0 ? <p className="hub__note">{ht('insights.empty')}</p> : null}
      <ul className="records__insights">
        {dashboard.insights.map((insight) => {
          const said = insightText(insight, dashboard.targetPercent)
          const Icon = ICONS[insight.tone] ?? Info
          const figure = SHOWS[insight.code]
          return said ? (
            <li key={insight.code} className={`records__insight records__insight--${insight.tone}`}>
              <Icon size={16} aria-hidden="true" />
              <span>
                {said}{' '}
                {figure ? (
                  <button type="button" className="records__link" onClick={() => onShow(figure)}>
                    {ht('insights.show')}
                  </button>
                ) : null}
              </span>
            </li>
          ) : null
        })}
      </ul>
    </Panel>
  )
}
