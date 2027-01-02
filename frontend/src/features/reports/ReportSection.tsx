import type { ReactNode } from 'react'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { Panel } from '../../components/Panel.tsx'
import type { Kept } from '../medical-requests/tracking/hub/useKept.ts'
import { rt } from './reportText.ts'

type ReportSectionProps<T> = {
  /** Its texts: `reports.{id}.title`, `.loading` and `.loadFailed`. */
  id: string
  icon: ReactNode
  report: Kept<T>
  children: (value: T) => ReactNode
}

/** One section: it loads, fails and tries again on its own. The last answer stays, dimmed, while the next one loads. */
export function ReportSection<T>({ id, icon, report: { value, busy, error, retry }, children }: ReportSectionProps<T>) {
  return (
    <Panel title={rt(`${id}.title`)} icon={icon} className="reports__section">
      {error ? (
        <InfoCallout tone="danger" title={rt(`${id}.loadFailed`)}>
          <p>{error}</p>
          <button type="button" className="button button--small" onClick={retry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      ) : value === null ? (
        <p role="status">{rt(`${id}.loading`)}</p>
      ) : (
        <div className={busy ? 'reports__busy' : undefined} aria-busy={busy}>
          {children(value)}
        </div>
      )}
    </Panel>
  )
}

/** A chart's numbers as a table, one click away. */
export function Numbers({ children }: { children: ReactNode }) {
  return (
    <details className="reports__numbers">
      <summary>{rt('showNumbers')}</summary>
      {children}
    </details>
  )
}
