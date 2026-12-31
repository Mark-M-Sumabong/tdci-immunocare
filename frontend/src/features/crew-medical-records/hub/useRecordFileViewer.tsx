import { useEffect, useRef, useState, type ReactNode } from 'react'
import { FilePreviewDialog, type FilePreviewState } from '../../../components/files/FilePreviewDialog.tsx'
import { saveBlob } from '../../../utils/saveBlob.ts'
import { describeProblem } from '../../medical-requests/services/http.ts'
import type { RecordFileRef, RecordPreviewService } from '../services/recordPreview.ts'
import { ht } from './recordsText.ts'

/** `name` is shown on screen only. */
export type ViewableFile = RecordFileRef & { name: string }

/** Opens a record's file in a dialog. The object URL lives as long as the dialog. */
export function useRecordFileViewer(crewId: number, service: Pick<RecordPreviewService, 'file'>): { view: (file: ViewableFile) => void; dialog: ReactNode; error: string | null } {
  const [open, setOpen] = useState<{ file: ViewableFile; type: string; state: FilePreviewState } | null>(null)
  const [error, setError] = useState<string | null>(null)
  const request = useRef<AbortController | null>(null)
  const url = useRef<string | null>(null)

  const release = () => {
    request.current?.abort()
    if (url.current) URL.revokeObjectURL(url.current)
    url.current = null
  }
  useEffect(() => release, [])

  const view = (file: ViewableFile) => {
    release()
    setError(null)
    const controller = new AbortController()
    request.current = controller
    setOpen({ file, type: '', state: { kind: 'loading' } })
    service.file(crewId, file, 'inline', controller.signal).then(
      (blob) => {
        if (controller.signal.aborted) return
        url.current = URL.createObjectURL(blob)
        setOpen({ file, type: blob.type, state: { kind: 'ready', url: url.current } })
      },
      () => {
        if (!controller.signal.aborted) setOpen({ file, type: '', state: { kind: 'error' } })
      },
    )
  }

  // Fetched again, so the access log records a download, not only a view.
  const download = async (file: ViewableFile) => {
    try {
      saveBlob(await service.file(crewId, file, 'attachment'), file.name)
    } catch (problem) {
      setError(ht('file.downloadFailed', { message: describeProblem(problem) }))
    }
  }

  const dialog = open ? (
    <FilePreviewDialog
      title={open.file.name}
      contentType={open.type}
      state={open.state}
      texts={{
        loading: ht('file.loading'),
        failed: ht('file.failed'),
        frameTitle: ht('file.frame', { name: open.file.name }),
        imageAlt: ht('file.frame', { name: open.file.name }),
        unsupported: ht('file.unsupported'),
        download: ht('file.download'),
        close: ht('file.close'),
      }}
      onDownload={() => void download(open.file)}
      onClose={() => {
        release()
        setOpen(null)
      }}
    />
  ) : null
  return { view, dialog, error }
}
