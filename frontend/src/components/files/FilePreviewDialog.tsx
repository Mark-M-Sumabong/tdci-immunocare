import { Download } from 'lucide-react'
import { Dialog } from '../Dialog.tsx'
import './files.css'

export type FilePreviewState = { kind: 'loading' } | { kind: 'ready'; url: string } | { kind: 'error' }

type FilePreviewDialogProps = {
  /** The dialog's title: usually the file name. */
  title: string
  /** application/pdf is shown in a frame, image/* as an image; anything else offers only the download. */
  contentType: string
  /** The file as an object URL (blob:), fetched by the caller with the user's access token. */
  state: FilePreviewState
  texts: {
    loading: string
    failed: string
    /** Names the PDF frame for screen readers, e.g. "Preview of Passport.pdf". */
    frameTitle: string
    /** The image's text alternative, e.g. "Preview of Passport.jpg". */
    imageAlt: string
    /** When the type can't be shown here. */
    unsupported: string
    download: string
    close: string
  }
  onDownload: () => void
  onClose: () => void
}

/**
 * A file shown in a modal dialog: a PDF in a frame (the browser's own viewer), an image as an image. The caller
 * fetches the file and owns the object URL (it revokes it when the dialog closes). The site's CSP allows blob:
 * frames and images for this; the file itself never runs anything (it is served with a sandbox policy).
 */
export function FilePreviewDialog({ title, contentType, state, texts, onDownload, onClose }: FilePreviewDialogProps) {
  const isPdf = contentType === 'application/pdf'
  const isImage = contentType.startsWith('image/')

  return (
    <Dialog
      title={title}
      onClose={onClose}
      size="wide"
      actions={
        <>
          <button type="button" className="button" onClick={onDownload} disabled={state.kind !== 'ready'}>
            <Download size={16} aria-hidden="true" />
            {texts.download}
          </button>
          <button type="button" className="button button--primary" onClick={onClose}>
            {texts.close}
          </button>
        </>
      }
    >
      <div className="file-preview" aria-live="polite" aria-busy={state.kind === 'loading'}>
        {state.kind === 'loading' ? (
          <p className="file-preview__message">{texts.loading}</p>
        ) : state.kind === 'error' ? (
          <p className="file-preview__message file-preview__message--error" role="alert">
            {texts.failed}
          </p>
        ) : isPdf ? (
          <iframe className="file-preview__frame" src={state.url} title={texts.frameTitle} />
        ) : isImage ? (
          <img className="file-preview__image" src={state.url} alt={texts.imageAlt} />
        ) : (
          <p className="file-preview__message">{texts.unsupported}</p>
        )}
      </div>
    </Dialog>
  )
}
