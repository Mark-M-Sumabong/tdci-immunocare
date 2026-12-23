import { useEffect, useRef, useState, type ReactNode } from 'react'
import { FilePreviewDialog, type FilePreviewState } from '../../../components/files/FilePreviewDialog.tsx'
import { describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { ContentDisposition, InitialDocument } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'

/** What View and Download need of a document: its id, name and type. */
export type ViewableDocument = Pick<InitialDocument, 'id' | 'fileName' | 'contentType'>

type Preview = { document: ViewableDocument; state: FilePreviewState }

export type DocumentViewer = {
  /** Shows the file in the preview dialog (audited as a view). */
  view: (document: ViewableDocument) => void
  /** Downloads the file (audited as a download). */
  download: (document: ViewableDocument) => Promise<void>
  /** Why the last download failed; null otherwise. */
  downloadError: string | null
  /** The preview dialog while open; render it anywhere in the card. */
  dialog: ReactNode
}

/** Where the viewer fetches a file from: the request's documents, or (Notes & Communication) a message's files. */
export type DocumentContentSource = Pick<RequestDetailService, 'documentContent'>

/**
 * View and Download for a request's documents, through the audited content endpoint: the preview's object URL and
 * request are released when it closes or the card unmounts. Shared by the documents list and the documents table, and
 * by a message's files (whose source reads them through their message).
 */
export function useDocumentViewer(requestId: number, service: DocumentContentSource): DocumentViewer {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.documents.${key}`, options)
  const [preview, setPreview] = useState<Preview | null>(null)
  const [downloadError, setDownloadError] = useState<string | null>(null)

  // The preview's object URL and request: revoked and aborted when it closes or the card unmounts.
  const previewUrl = useRef<string | null>(null)
  const previewRequest = useRef<AbortController | null>(null)
  const releasePreview = () => {
    previewRequest.current?.abort()
    previewRequest.current = null
    if (previewUrl.current) {
      URL.revokeObjectURL(previewUrl.current)
      previewUrl.current = null
    }
  }
  useEffect(
    () => () => {
      previewRequest.current?.abort()
      if (previewUrl.current) {
        URL.revokeObjectURL(previewUrl.current)
      }
    },
    [],
  )

  const fetchFile = async (document: ViewableDocument, disposition: ContentDisposition, signal?: AbortSignal) => {
    const blob = await service.documentContent(requestId, document.id, disposition, signal)
    // Typed as the API detected it at upload, so the browser shows a PDF as a PDF.
    return new Blob([blob], { type: document.contentType })
  }

  const view = (document: ViewableDocument) => {
    releasePreview()
    const controller = new AbortController()
    previewRequest.current = controller
    setPreview({ document, state: { kind: 'loading' } })
    fetchFile(document, 'inline', controller.signal).then(
      (blob) => {
        if (controller.signal.aborted) {
          return
        }
        previewUrl.current = URL.createObjectURL(blob)
        setPreview({ document, state: { kind: 'ready', url: previewUrl.current } })
      },
      () => {
        if (!controller.signal.aborted) {
          setPreview({ document, state: { kind: 'error' } })
        }
      },
    )
  }

  const closePreview = () => {
    releasePreview()
    setPreview(null)
  }

  const download = async (document: ViewableDocument) => {
    setDownloadError(null)
    try {
      // Fetched again as a download, so the access log records a download, not a view.
      const url = URL.createObjectURL(await fetchFile(document, 'attachment'))
      const link = window.document.createElement('a')
      link.href = url
      link.download = document.fileName
      link.click()
      // Give the browser a moment to start the download before the URL goes.
      window.setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch (error) {
      setDownloadError(text('downloadFailed', { message: describeProblem(error) }))
    }
  }

  const dialog = preview ? (
    <FilePreviewDialog
      title={preview.document.fileName}
      contentType={preview.document.contentType}
      state={preview.state}
      texts={{
        loading: text('preview.loading'),
        failed: text('preview.failed'),
        frameTitle: text('preview.frameTitle', { name: preview.document.fileName }),
        imageAlt: text('preview.imageAlt', { name: preview.document.fileName }),
        unsupported: text('preview.unsupported'),
        download: text('preview.download'),
        close: text('preview.close'),
      }}
      onDownload={() => void download(preview.document)}
      onClose={closePreview}
    />
  ) : null

  return { view, download, downloadError, dialog }
}
