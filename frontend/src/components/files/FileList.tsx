import type { ReactNode } from 'react'
import { CircleAlert, FileImage, FileText, File as FileIcon, LoaderCircle } from 'lucide-react'
import './files.css'

type FileListProps = {
  /** Names the list for screen readers when no visible heading does (or use labelledBy). */
  label?: string
  labelledBy?: string
  children: ReactNode
  className?: string
}

/** A list of files (FileRow items); screen readers announce how many there are. */
export function FileList({ label, labelledBy, children, className }: FileListProps) {
  return (
    <ul className={`file-list${className ? ` ${className}` : ''}`} aria-label={labelledBy ? undefined : label} aria-labelledby={labelledBy}>
      {children}
    </ul>
  )
}

export type FileRowStatus = { kind: 'uploading'; text: string } | { kind: 'error'; text: string }

type FileRowProps = {
  fileName: string
  /** The file's type, for its icon: e.g. "application/pdf" or "image/png". */
  contentType: string
  /** A second line, e.g. "2.4 MB · Uploaded Dec 7, 2026". */
  meta?: string
  /** The row's own checkbox, e.g. "Include in request"; `label` names it for screen readers. */
  include?: { checked: boolean; onChange: (checked: boolean) => void; label: string; disabled?: boolean }
  /** A control for the row, e.g. the document type select; it must have its own accessible name. */
  control?: ReactNode
  /** Buttons for the row, e.g. View and Remove; each must have an accessible name that includes the file name. */
  actions?: ReactNode
  /** While the file uploads, or why it failed; replaces `meta`. */
  status?: FileRowStatus
  className?: string
}

/** The icon of a file's type (PDF, image or other); decorative, so screen readers skip it. */
export function FileTypeIcon({ contentType }: { contentType: string }) {
  if (contentType === 'application/pdf') {
    return <FileText className="file-row__type file-row__type--pdf" size={20} aria-hidden="true" />
  }
  if (contentType.startsWith('image/')) {
    return <FileImage className="file-row__type file-row__type--image" size={20} aria-hidden="true" />
  }
  return <FileIcon className="file-row__type" size={20} aria-hidden="true" />
}

/**
 * One file in a FileList: an optional checkbox, the type icon, the name with its details or status, a control (e.g.
 * a select) and actions. Long names wrap instead of pushing the controls off narrow screens. The texts and the
 * controls' names come from the caller.
 */
export function FileRow({ fileName, contentType, meta, include, control, actions, status, className }: FileRowProps) {
  return (
    <li
      className={`file-row${status ? ` file-row--${status.kind}` : ''}${include && !include.checked ? ' file-row--excluded' : ''}${className ? ` ${className}` : ''}`}
      aria-busy={status?.kind === 'uploading' ? true : undefined}
    >
      {include ? (
        <input
          type="checkbox"
          className="file-row__include"
          checked={include.checked}
          disabled={include.disabled}
          onChange={(event) => include.onChange(event.target.checked)}
          aria-label={include.label}
        />
      ) : null}
      <FileTypeIcon contentType={contentType} />
      <span className="file-row__text">
        <span className="file-row__name">{fileName}</span>
        {status ? (
          <span className={`file-row__status file-row__status--${status.kind}`} role={status.kind === 'error' ? 'alert' : 'status'}>
            {status.kind === 'uploading' ? (
              <LoaderCircle className="file-row__spinner" size={14} aria-hidden="true" />
            ) : (
              <CircleAlert size={14} aria-hidden="true" />
            )}
            {status.text}
          </span>
        ) : meta ? (
          <span className="file-row__meta">{meta}</span>
        ) : null}
      </span>
      {control ? <span className="file-row__control">{control}</span> : null}
      {actions ? <span className="file-row__actions">{actions}</span> : null}
    </li>
  )
}
