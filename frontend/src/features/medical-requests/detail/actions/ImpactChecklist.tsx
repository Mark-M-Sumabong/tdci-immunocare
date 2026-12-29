import { AlertTriangle, CheckCircle2, ShieldCheck, XCircle } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { at, impactSummary, impactText, sortImpact } from './actionText.ts'
import type { ImpactCheck, ImpactStatus } from './types.ts'

const ICONS: Record<ImpactStatus, typeof CheckCircle2> = { pass: CheckCircle2, warn: AlertTriangle, fail: XCircle }

type ImpactChecklistProps = {
  /** The page's own title for it; "Impact Check" by default. */
  title?: string
  /** The preview's checks; null before the first one. */
  checks: readonly ImpactCheck[] | null
  /** A newer preview is loading; the last checks stay on screen. */
  checking?: boolean
  /** Why the last preview failed. */
  error?: string | null
  /** A check's sentence, for checks that aren't a request action's. */
  describe?: (check: ImpactCheck) => string
  /** Shown before the first preview. */
  empty?: string
}

/** What the server says the change would affect: problems first, then warnings, then what passed. */
export function ImpactChecklist({ title = at('impact.title'), checks, checking = false, error, describe = impactText, empty = at('impact.empty') }: ImpactChecklistProps) {
  return (
    <Panel title={title} icon={<ShieldCheck size={18} aria-hidden="true" />}>
      {/* Announced as the form changes: only the count, not every line again. */}
      <p className="impact-checklist__summary" role="status">
        {checking ? at('impact.checking') : checks ? impactSummary(checks) : error ? '' : empty}
      </p>
      {error ? <p role="alert">{at('loadFailed', { message: error })}</p> : null}
      {checks ? (
        <ul className="impact-checklist" aria-label={at('impact.listLabel')} aria-busy={checking || undefined}>
          {sortImpact(checks).map((check, index) => {
            const Icon = ICONS[check.status]
            return (
              <li key={`${check.key}-${index}`} className={`impact-checklist__item impact-checklist__item--${check.status}`}>
                <Icon size={18} aria-hidden="true" />
                <span>
                  <span className="visually-hidden">{at(`impact.status.${check.status}`)}: </span>
                  {describe(check)}
                </span>
              </li>
            )
          })}
        </ul>
      ) : null}
    </Panel>
  )
}
