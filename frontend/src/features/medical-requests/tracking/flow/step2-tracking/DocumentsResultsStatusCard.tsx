import { FileText } from 'lucide-react'
import { StatusBadge } from '../../../../../components/feedback/StatusBadge.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { DocumentStatusList } from '../../hub/DocumentStatusList.tsx'
import type { RequestTracking } from '../../types.ts'
import { ft, resultsText } from '../flowText.ts'

/** Statuses only: no file names, and for a clinical document without access not even its type. Never the outcome. */
export function DocumentsResultsStatusCard({ documents: { documents, results } }: Pick<RequestTracking, 'documents'>) {
  const status = results.status === 'released' ? 'released' : results.status === 'none' ? 'none' : 'pending'
  return (
    <Panel title={ft('view.documents')} icon={<FileText size={18} aria-hidden="true" />}>
      <div className="track__stack track__stack--wide">
        <DocumentStatusList documents={documents} />
        <div className="track__result-line">
          <span className="hub__stack">
            <span className="hub__strong">{ft('view.results')}</span>
            <span className="hub__muted">{resultsText(results)}</span>
          </span>
          <StatusBadge label={ft(`view.resultStatus.${status}`)} tone={status === 'released' ? 'success' : 'neutral'} />
        </div>
      </div>
    </Panel>
  )
}
