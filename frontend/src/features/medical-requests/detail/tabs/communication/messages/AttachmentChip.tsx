import { Download, FileText, X } from 'lucide-react'
import { formatFileSize } from '../../../../../../components/files/fileSize.ts'
import { ct } from '../communicationText.ts'

type AttachmentChipProps = {
  fileName: string
  documentType: string
  sizeBytes: number
  /** Opens the file in the preview (audited as a view); absent for a file not on a message yet. */
  onOpen?: () => void
  /** Downloads it (audited as a download). */
  onDownload?: () => void
  /** Takes a chosen file off the message being written. */
  onRemove?: () => void
  /** "Uploading…" or why it failed, for a file being added. */
  status?: string
}

/** A file on a message, or one being attached: its name, type and size, with Open and Download or Remove. */
export function AttachmentChip({ fileName, documentType, sizeBytes, onOpen, onDownload, onRemove, status }: AttachmentChipProps) {
  return (
    <span className="comm-chip">
      <FileText size={16} aria-hidden="true" />
      {onOpen ? (
        <button type="button" className="comm-chip__name comm-link" onClick={onOpen} aria-label={ct('attachment.open', { name: fileName })}>
          {fileName}
        </button>
      ) : (
        <span className="comm-chip__name">{fileName}</span>
      )}
      <span className="comm-chip__meta">{status ?? ct('attachment.summary', { type: documentType, size: formatFileSize(sizeBytes) })}</span>
      {onDownload ? (
        <button type="button" className="comm-icon-button" onClick={onDownload} aria-label={ct('attachment.download', { name: fileName })} title={ct('attachment.download', { name: fileName })}>
          <Download size={14} aria-hidden="true" />
        </button>
      ) : null}
      {onRemove ? (
        <button type="button" className="comm-icon-button" onClick={onRemove} aria-label={ct('composer.files.remove', { name: fileName })} title={ct('composer.files.remove', { name: fileName })}>
          <X size={14} aria-hidden="true" />
        </button>
      ) : null}
    </span>
  )
}
