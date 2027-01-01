import { AlertTriangle, CheckCircle2, Info, Lightbulb, XCircle, type LucideIcon } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { complianceInsightText, ct } from './complianceText.ts'
import type { ComplianceCategory, ComplianceInsight, ComplianceReport } from './types.ts'

const ICONS: Record<string, LucideIcon> = { positive: CheckCircle2, warning: AlertTriangle, critical: XCircle }

type ComplianceInsightsCardProps = {
  report: ComplianceReport
  /** Left out when the report is filtered by status already. */
  onShow?: (category: ComplianceCategory) => void
}

/** The server's fixed rules over the same figures, in words. Nothing is inferred about anyone's health. */
export function ComplianceInsightsCard({ report, onShow }: ComplianceInsightsCardProps) {
  // TODO(reminders): "Schedule automated reminders" once the app can run work on its own; there are no background jobs yet.
  const line = (insight: ComplianceInsight) => {
    const said = complianceInsightText(insight)
    const Icon = ICONS[insight.tone] ?? Info
    return said ? (
      <li key={insight.code} className={`records__insight records__insight--${insight.tone}`}>
        <Icon size={16} aria-hidden="true" />
        <span>
          {said}{' '}
          {insight.code === 'resolve-non-compliant' && onShow ? (
            <button type="button" className="records__link print-hidden" onClick={() => onShow('non-compliant')}>
              {ct('insights.show')}
            </button>
          ) : null}
        </span>
      </li>
    ) : null
  }
  return (
    <Panel title={ct('insights.title')} icon={<Lightbulb size={18} aria-hidden="true" />}>
      {report.insights.length + report.recommendations.length === 0 ? <p className="hub__note">{ct('insights.empty')}</p> : null}
      <ul className="records__insights">{report.insights.map(line)}</ul>
      {report.recommendations.length > 0 ? (
        <>
          <h3 className="compliance__subtitle">{ct('insights.recommended')}</h3>
          <ul className="records__insights">{report.recommendations.map(line)}</ul>
        </>
      ) : null}
    </Panel>
  )
}
