import { useId, useRef, useState, type DragEvent } from 'react'
import { CloudUpload } from 'lucide-react'
import './files.css'

type FileDropZoneProps = {
  /** The visible prompt, e.g. "Drag & drop files here, or". */
  prompt: string
  /** The button that opens the file picker, e.g. "Browse files". */
  browseLabel: string
  /** What is accepted, e.g. "PDF, JPG or PNG, up to 10 MB each"; also read with the button. */
  hint: string
  /** The file picker's filter, e.g. ".pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png". */
  accept: string
  multiple?: boolean
  disabled?: boolean
  /** Shown under the zone, e.g. why the last files were refused; read with the button. */
  error?: string
  /** The chosen or dropped files, in order. The caller checks them; nothing is refused here. */
  onFiles: (files: File[]) => void
  className?: string
}

/**
 * Where files are added: dropped onto the zone, or chosen with the Browse button (the way for keyboard and
 * screen-reader users; the file input itself is hidden from them). Choosing the same file again works.
 */
export function FileDropZone({ prompt, browseLabel, hint, accept, multiple = true, disabled = false, error, onFiles, className }: FileDropZoneProps) {
  const input = useRef<HTMLInputElement>(null)
  const hintId = useId()
  const errorId = useId()
  // Counts dragenter/dragleave pairs: moving over the zone's own children fires them too.
  const [dragDepth, setDragDepth] = useState(0)
  const active = dragDepth > 0 && !disabled

  const take = (files: FileList | null) => {
    if (files && files.length > 0 && !disabled) {
      onFiles(Array.from(files))
    }
  }

  const hasFiles = (event: DragEvent) => Array.from(event.dataTransfer.types).includes('Files')

  return (
    <div
      className={`file-drop${active ? ' file-drop--active' : ''}${disabled ? ' file-drop--disabled' : ''}${error ? ' file-drop--error' : ''}${className ? ` ${className}` : ''}`}
      onDragEnter={(event) => {
        if (hasFiles(event)) {
          event.preventDefault()
          setDragDepth((depth) => depth + 1)
        }
      }}
      onDragOver={(event) => {
        if (hasFiles(event)) {
          // Needed for the drop to be allowed.
          event.preventDefault()
          event.dataTransfer.dropEffect = disabled ? 'none' : 'copy'
        }
      }}
      onDragLeave={(event) => {
        if (hasFiles(event)) {
          setDragDepth((depth) => Math.max(0, depth - 1))
        }
      }}
      onDrop={(event) => {
        event.preventDefault()
        setDragDepth(0)
        take(event.dataTransfer.files)
      }}
    >
      <CloudUpload className="file-drop__icon" size={28} aria-hidden="true" />
      <p className="file-drop__prompt">
        {prompt}{' '}
        <button
          type="button"
          className="file-drop__browse"
          onClick={() => input.current?.click()}
          disabled={disabled}
          aria-describedby={error ? `${hintId} ${errorId}` : hintId}
        >
          {browseLabel}
        </button>
      </p>
      <p id={hintId} className="file-drop__hint">
        {hint}
      </p>
      {error ? (
        <p id={errorId} className="file-drop__error" role="alert">
          {error}
        </p>
      ) : null}
      <input
        ref={input}
        type="file"
        className="file-drop__input"
        accept={accept}
        multiple={multiple}
        disabled={disabled}
        tabIndex={-1}
        aria-hidden="true"
        onChange={(event) => {
          take(event.target.files)
          // Cleared, so choosing the same file again fires a change.
          event.target.value = ''
        }}
      />
    </div>
  )
}
