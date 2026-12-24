import { useState } from 'react'
import { Download, Eye, Paperclip, RefreshCw, Upload } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { SuccessBanner } from '../../../../components/feedback/SuccessBanner.tsx'
import { FileList, FileRow } from '../../../../components/files/FileList.tsx'
import { formatFileSize } from '../../../../components/files/fileSize.ts'
import { formatMoment } from '../../create/format.ts'
import type { RequestDetailService } from '../../services/requestDetailService.ts'
import type { RequestDetail } from '../../types/requestDetail.ts'
import { DocumentFileDialog, type FileDialogMode } from '../DocumentFileDialog.tsx'
import { sectionOf, uploadMode } from '../documentsTabModel.ts'
import { docText } from '../documentReviewText.ts'
import { useDocumentViewer } from '../useDocumentViewer.tsx'
import { useDocumentsTab } from '../useRequestDetail.ts'
import { at } from './actionText.ts'

type RequestDocumentsCardProps = {
  title: string
  /** Under the title; by default that files don't wait for the change's approval. */
  note?: string
  detail: RequestDetail
  service: RequestDetailService
  /** After a file was added or replaced: the page loads the request again, keeping the form. */
  onChanged: () => void
}

/**
 * Edit's Updated Documents, Reschedule's Related Documents and Escalate's Attachments: the request's documents with the Documents tab's own
 * Attach and Replace. They apply at once and are reviewed there; they are never part of the change waiting for approval.
 */
export function RequestDocumentsCard({ title, note = at('edit.documents.note'), detail, service, onChanged }: RequestDocumentsCardProps) {
  const documents = useDocumentsTab(detail.id, true, false, service)
  const viewer = useDocumentViewer(detail.id, service)
  const [mode, setMode] = useState<FileDialogMode | null>(null)
  const [done, setDone] = useState<{ key: 'uploaded' | 'replaced'; at: number } | null>(null)
  const { state } = documents
  const sections = state.kind === 'loaded' ? state.value.sections : []
  const uploads = sectionOf(sections, 'uploadedDocuments')
  const requirements = sectionOf(sections, 'requiredDocumentsChecklist')?.requirements ?? []
  const canUpload = state.kind === 'loaded' && state.value.allowedActions.includes('upload')

  const reload = () => {
    documents.refresh()
    onChanged()
  }

  return (
    <Panel
      title={title}
      icon={<Paperclip size={18} aria-hidden="true" />}
      action={
        canUpload ? (
          <button
            type="button"
            className="button button--small print-hidden"
            onClick={() => setMode(uploadMode(requirements, detail.allowedActions.includes('upload-document')))}
          >
            <Upload size={14} aria-hidden="true" />
            {at('edit.documents.attach')}
          </button>
        ) : undefined
      }
    >
      <p className="action-page__muted">{note}</p>
      {done ? <SuccessBanner key={done.at} title={docText(`done.${done.key}`)} headingLevel={3} /> : null}
      {state.kind === 'loading' ? (
        <p role="status">{at('loading')}</p>
      ) : state.kind !== 'loaded' || !uploads ? (
        <p role="alert">{at('loadFailed', { message: state.kind === 'error' ? state.message : at('problems.notFound') })}</p>
      ) : uploads.documents.length === 0 ? (
        <p className="action-page__muted">{at('documents.empty')}</p>
      ) : (
        <FileList label={at('edit.documents.listLabel')}>
          {uploads.documents.map((document) => (
            <FileRow
              key={document.id}
              fileName={document.fileName}
              contentType={document.contentType}
              meta={`${document.documentType} · ${at('documents.meta', { size: formatFileSize(document.sizeBytes), time: formatMoment(document.uploadedAt) })}`}
              actions={
                <>
                  {document.allowedActions.includes('view') ? (
                    <button
                      type="button"
                      className="button button--small print-hidden"
                      aria-label={at('documents.viewNamed', { name: document.fileName })}
                      onClick={() => viewer.view(document)}
                    >
                      <Eye size={14} aria-hidden="true" />
                      {at('documents.view')}
                    </button>
                  ) : null}
                  {document.allowedActions.includes('download') ? (
                    <button
                      type="button"
                      className="button button--small print-hidden"
                      aria-label={at('documents.downloadNamed', { name: document.fileName })}
                      onClick={() => void viewer.download(document)}
                    >
                      <Download size={14} aria-hidden="true" />
                      {at('documents.download')}
                    </button>
                  ) : null}
                  {document.allowedActions.includes('replace') ? (
                    <button
                      type="button"
                      className="button button--small print-hidden"
                      aria-label={docText('rowActions.replaceNamed', { name: document.fileName })}
                      onClick={() => setMode({ kind: 'replace', document })}
                    >
                      <RefreshCw size={14} aria-hidden="true" />
                      {docText('rowActions.replace')}
                    </button>
                  ) : null}
                </>
              }
            />
          ))}
        </FileList>
      )}
      {viewer.downloadError ? <p role="alert">{viewer.downloadError}</p> : null}
      {viewer.dialog}
      {mode ? (
        <DocumentFileDialog
          requestId={detail.id}
          requestNumber={detail.requestNumber}
          mode={mode}
          service={service}
          onClose={() => setMode(null)}
          onDone={() => {
            setDone({ key: mode.kind === 'replace' ? 'replaced' : 'uploaded', at: Date.now() })
            setMode(null)
            reload()
          }}
          onChanged={reload}
        />
      ) : null}
    </Panel>
  )
}
