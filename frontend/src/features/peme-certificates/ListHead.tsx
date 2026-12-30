import { Download } from 'lucide-react'
import { pt } from './certificateText.ts'
import type { ExportMessage } from './useExport.ts'

type ListHeadProps = {
  title: string
  /** What this user's list leaves out, if anything. */
  note: string | null
  /** Missing without the right to export. */
  onExport?: () => void
  /** Nothing to export yet. */
  empty: boolean
  message: ExportMessage | null
}

/** A list's title, its export and what the export did. */
export function ListHead({ title, note, onExport, empty, message }: ListHeadProps) {
  return (
    <>
      <div className="workforce__list-head">
        <h2 className="hub__group-title">{title}</h2>
        {onExport ? (
          <button type="button" className="button button--small" disabled={empty || message?.kind === 'working'} onClick={onExport}>
            <Download size={15} aria-hidden="true" />
            {pt('export.button')}
          </button>
        ) : null}
      </div>
      {note ? <p className="hub__muted peme__only-required">{note}</p> : null}
      <div role="status">{message ? <p className={message.kind === 'failed' ? 'hub__problem' : 'hub__note'}>{message.text}</p> : null}</div>
    </>
  )
}
