import { GitCommitVertical } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import type { Loaded } from '../../../useRequestDetail.ts'
import { auditText, formatAt, performerParts, versionChanges } from '../auditText.ts'
import type { VersionsData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * Version History (A3, section 18.3): v1.0 at submission, then one minor version per change to the request's data
 * (edits, schedule confirmations, reschedules), newest first. Status changes and results aren't versions.
 */
export function VersionHistorySection({ versions, title = auditText('versions.title') }: { versions: Loaded<VersionsData>; title?: string }) {
  const { state } = versions
  return (
    <Panel title={title} icon={<GitCommitVertical size={18} aria-hidden="true" />}>
      {state.kind === 'loading' ? (
        <p className="audit-tab__muted" role="status">
          {auditText('loading')}
        </p>
      ) : state.kind !== 'loaded' ? (
        <SectionFailed onRetry={state.kind === 'error' ? versions.retry : undefined} />
      ) : state.value.items.length === 0 ? (
        <p className="audit-tab__muted">{auditText('versions.empty')}</p>
      ) : (
        <>
          <table className="audit-tab__rail-table">
            <caption className="visually-hidden">{auditText('versions.caption')}</caption>
            <thead>
              <tr>
                <th scope="col">{auditText('versions.columns.version')}</th>
                <th scope="col">{auditText('versions.columns.changes')}</th>
                <th scope="col">{auditText('versions.columns.by')}</th>
                <th scope="col">{auditText('versions.columns.at')}</th>
              </tr>
            </thead>
            <tbody>
              {state.value.items.map((version) => (
                <tr key={version.version}>
                  <th scope="row" className="audit-tab__version">
                    {auditText('versions.version', { version: version.version })}
                  </th>
                  <td>{versionChanges(version)}</td>
                  <td>{performerParts(version.by).name}</td>
                  <td>
                    <time dateTime={version.at}>{formatAt(version.at)}</time>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className="audit-tab__note">{auditText('versions.note')}</p>
        </>
      )}
    </Panel>
  )
}
