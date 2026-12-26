import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { formatMoment } from '../../create/format.ts'
import { dt } from '../../detail/detailText.ts'
import { documentBadge } from '../../detail/documentReviewText.ts'
import type { DocumentStatus } from '../types.ts'
import { ht } from './hubText.ts'

/** Each document's type, stage and status, for the preview and View Tracking. A restricted one shows no type and no time. */
export function DocumentStatusList({ documents }: { documents: readonly DocumentStatus[] }) {
  if (documents.length === 0) {
    return <p className="hub__note">{ht('preview.noDocuments')}</p>
  }
  return (
    <ul className="hub__preview-list">
      {documents.map((document, index) => (
        <li key={index}>
          <span className="hub__stack">
            <span className="hub__strong">{document.documentType ?? ht('preview.restrictedDocument')}</span>
            <span className="hub__muted">
              {[dt(`overview.stageDocuments.stage.${document.stage}`), document.uploadedAt ? ht('preview.uploaded', { time: formatMoment(document.uploadedAt) }) : null]
                .filter(Boolean)
                .join(' · ')}
            </span>
          </span>
          <StatusBadge {...documentBadge(document.status)} />
        </li>
      ))}
    </ul>
  )
}
