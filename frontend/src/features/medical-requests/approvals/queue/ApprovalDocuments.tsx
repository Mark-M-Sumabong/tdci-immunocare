import { useEffect } from 'react'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { SectionFailed } from '../../../../components/feedback/SectionFailed.tsx'
import { sectionOf } from '../../detail/documentsTabModel.ts'
import { UploadedDocumentsTable } from '../../detail/UploadedDocumentsTable.tsx'
import { useDocumentViewer } from '../../detail/useDocumentViewer.tsx'
import type { RequestDetailService } from '../../services/requestDetailService.ts'
import { useKept } from '../../tracking/hub/useKept.ts'
import { qt } from './queueText.ts'

type ApprovalDocumentsProps = {
  requestId: number
  round: number
  service: RequestDetailService
  /** Known once they are read: listing them is logged, so they aren't read before this tab is opened. */
  onCount: (count: number) => void
}

/** The Documents tab's own list, with View and Download. Reviewing them stays on the request's page. */
export function ApprovalDocuments({ requestId, round, service, onCount }: ApprovalDocumentsProps) {
  const viewer = useDocumentViewer(requestId, service)
  const { value, error, retry } = useKept(`${requestId}-${round}`, (signal) => service.documents(requestId, false, signal))
  const uploads = value ? sectionOf(value.sections, 'uploadedDocuments') : null
  const count = uploads?.documents.length

  useEffect(() => {
    if (count !== undefined) {
      onCount(count)
    }
  }, [count, onCount])

  if (error) {
    return (
      <InfoCallout tone="danger">
        <p>{qt('preview.loadFailed', { message: error })}</p>
        <button type="button" className="button button--small" onClick={retry}>
          {qt('preview.retry')}
        </button>
      </InfoCallout>
    )
  }
  if (!value) {
    return <p role="status">{qt('preview.loading')}</p>
  }
  if (!uploads) {
    return <SectionFailed message={qt('preview.loadFailed', { message: '' })} />
  }
  return (
    <div>
      {uploads.documents.length === 0 ? <p className="hub__note">{qt('preview.noDocuments')}</p> : <UploadedDocumentsTable documents={uploads.documents} viewer={viewer} />}
      {viewer.downloadError ? <SectionFailed message={viewer.downloadError} /> : null}
      {viewer.dialog}
    </div>
  )
}
