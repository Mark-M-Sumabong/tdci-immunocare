import { Download } from 'lucide-react'
import type { ReactNode } from 'react'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { Panel } from '../../components/Panel.tsx'
import type { Kept } from '../medical-requests/tracking/hub/useKept.ts'
import { useExport } from '../peme-certificates/useExport.ts'
import type { ExportedFile } from '../workforce-readiness/services/index.ts'
import { rt } from './reportText.ts'

/** Downloads one of a section's tables, e.g. `months`. */
export type ExportTable = (table: string) => void

type ReportSectionProps<T> = {
  /** Its texts: `reports.{id}.title`, `.loading` and `.loadFailed`. */
  id: string
  icon: ReactNode
  report: Kept<T>
  /** Loads one of its tables as a file, with the filters now chosen. */
  file: (table: string) => Promise<ExportedFile>
  /** `onExport` is missing while the figures on screen aren't those the file would hold, or a file is on its way. */
  children: (value: T, onExport?: ExportTable) => ReactNode
}

/** One section: it loads, fails and tries again on its own. The last answer stays, dimmed, while the next one loads. */
export function ReportSection<T>({ id, icon, report: { value, busy, error, retry }, file, children }: ReportSectionProps<T>) {
  const { message, start } = useExport()
  const canExport = !busy && message?.kind !== 'working'
  return (
    <Panel title={rt(`${id}.title`)} icon={icon} className="reports__section">
      <div role="status" className="reports__message">{message ? <p className={message.kind === 'failed' ? 'hub__problem' : 'hub__note'}>{message.text}</p> : null}</div>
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
          {children(value, canExport ? (table) => void start(() => file(table)) : undefined)}
        </div>
      )}
    </Panel>
  )
}

function ExportButton({ name, onExport }: { name: string; onExport?: () => void }) {
  return (
    <button type="button" className="button button--small print-hidden" disabled={!onExport} onClick={onExport} aria-label={rt('exportTable', { name })}>
      <Download size={15} aria-hidden="true" />
      {rt('export')}
    </button>
  )
}

type Exported = { onExport?: () => void }

/** A table's title and its export. */
export function TableHeading({ title, onExport }: { title: string } & Exported) {
  return (
    <div className="reports__table-head">
      <h3 className="reports__heading">{title}</h3>
      <ExportButton name={title} onExport={onExport} />
    </div>
  )
}

/** A chart's numbers as a table, one click away, and as a file. */
export function Numbers({ name, onExport, children }: { name: string; children: ReactNode } & Exported) {
  return (
    <div className="reports__numbers-row">
      <details className="reports__numbers">
        <summary>{rt('showNumbers')}</summary>
        <div className="reports__table">{children}</div>
      </details>
      <ExportButton name={name} onExport={onExport} />
    </div>
  )
}
