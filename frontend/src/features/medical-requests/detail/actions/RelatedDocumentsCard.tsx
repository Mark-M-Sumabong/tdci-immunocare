import { useRef, useState } from 'react'
import { Download, Eye, Paperclip, X } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { FileDropZone } from '../../../../components/files/FileDropZone.tsx'
import { FileList, FileRow, type FileRowStatus } from '../../../../components/files/FileList.tsx'
import { formatFileSize } from '../../../../components/files/fileSize.ts'
import { formatMoment } from '../../create/format.ts'
import { describeProblem } from '../../services/http.ts'
import { AttachmentLimits } from '../../types/medicalRequest.ts'
import { useDocumentViewer, type DocumentContentSource } from '../useDocumentViewer.tsx'
import { at } from './actionText.ts'
import type { ChangeRequestFile } from './types.ts'

type RelatedDocumentsCardProps = {
  requestId: number
  files: readonly ChangeRequestFile[]
  /** Where View and Download read a file, through its audited endpoint; without it the files are only listed. */
  source?: DocumentContentSource
  /** Adds a file at the `change-request` stage; without it the card is read-only. The server checks the content. */
  upload?: (file: File) => Promise<void>
  /** After each file was added: the caller loads the files again. */
  onUploaded?: () => void
}

type Pending = { id: number; file: File; status: FileRowStatus }

const NO_SOURCE: DocumentContentSource = { documentContent: () => Promise.reject(new Error('No content source')) }

/** The files of a change request, with the usual upload rules: PDF, JPG or PNG, up to 10 MB each, ten at most. */
export function RelatedDocumentsCard({ requestId, files, source, upload, onUploaded }: RelatedDocumentsCardProps) {
  const viewer = useDocumentViewer(requestId, source ?? NO_SOURCE)
  const [pending, setPending] = useState<Pending[]>([])
  const [error, setError] = useState<string | undefined>(undefined)
  const nextId = useRef(1)
  const uploading = pending.filter((row) => row.status.kind === 'uploading').length

  const setStatus = (id: number, status: FileRowStatus) => setPending((rows) => rows.map((row) => (row.id === id ? { ...row, status } : row)))
  const drop = (id: number) => setPending((rows) => rows.filter((row) => row.id !== id))

  const add = async (chosen: File[]) => {
    if (!upload) {
      return
    }
    if (files.length + uploading + chosen.length > AttachmentLimits.MaxFiles) {
      setError(at('documents.tooMany', { max: AttachmentLimits.MaxFiles }))
      return
    }
    setError(undefined)
    const rows = chosen.map((file): Pending => ({
      id: nextId.current++,
      file,
      status:
        file.size > AttachmentLimits.MaxFileBytes
          ? { kind: 'error', text: at('documents.tooLarge') }
          : { kind: 'uploading', text: at('documents.uploading') },
    }))
    setPending((current) => [...current, ...rows])
    // One at a time, in the order chosen, so the list keeps that order.
    for (const row of rows.filter((candidate) => candidate.status.kind === 'uploading')) {
      try {
        await upload(row.file)
        drop(row.id)
        onUploaded?.()
      } catch (problem: unknown) {
        setStatus(row.id, { kind: 'error', text: at('documents.uploadFailed', { message: describeProblem(problem) }) })
      }
    }
  }

  return (
    <Panel title={at('documents.title')} icon={<Paperclip size={18} aria-hidden="true" />}>
      {files.length === 0 && pending.length === 0 ? <p className="action-page__muted">{at('documents.empty')}</p> : null}
      {files.length > 0 || pending.length > 0 ? (
        <FileList label={at('documents.listLabel')}>
          {files.map((file) => {
            const document = { id: file.attachmentId, fileName: file.fileName, contentType: file.contentType }
            return (
              <FileRow
                key={file.attachmentId}
                fileName={file.fileName}
                contentType={file.contentType}
                meta={at('documents.meta', { size: formatFileSize(file.sizeBytes), time: formatMoment(file.uploadedAt) })}
                actions={
                  source ? (
                    <>
                      <button
                        type="button"
                        className="button button--small"
                        aria-label={at('documents.viewNamed', { name: file.fileName })}
                        onClick={() => viewer.view(document)}
                      >
                        <Eye size={14} aria-hidden="true" />
                        {at('documents.view')}
                      </button>
                      <button
                        type="button"
                        className="button button--small"
                        aria-label={at('documents.downloadNamed', { name: file.fileName })}
                        onClick={() => void viewer.download(document)}
                      >
                        <Download size={14} aria-hidden="true" />
                        {at('documents.download')}
                      </button>
                    </>
                  ) : undefined
                }
              />
            )
          })}
          {pending.map((row) => (
            <FileRow
              key={`pending-${row.id}`}
              fileName={row.file.name}
              contentType={row.file.type}
              status={row.status}
              actions={
                row.status.kind === 'error' ? (
                  <button
                    type="button"
                    className="button button--small"
                    aria-label={at('documents.dismissNamed', { name: row.file.name })}
                    onClick={() => drop(row.id)}
                  >
                    <X size={14} aria-hidden="true" />
                    {at('documents.dismiss')}
                  </button>
                ) : undefined
              }
            />
          ))}
        </FileList>
      ) : null}
      {viewer.downloadError ? <p role="alert">{viewer.downloadError}</p> : null}
      {upload ? (
        <FileDropZone
          className="related-documents__add print-hidden"
          prompt={at('documents.prompt')}
          browseLabel={at('documents.browse')}
          hint={at('documents.hint')}
          accept={AttachmentLimits.Accept}
          disabled={uploading > 0}
          error={error}
          onFiles={(chosen) => void add(chosen)}
        />
      ) : null}
      {viewer.dialog}
    </Panel>
  )
}
