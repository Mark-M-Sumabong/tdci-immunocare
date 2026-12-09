import type { ReactNode } from 'react'
import { FileTypeIcon } from './FileList.tsx'
import './DocumentTable.css'

/** One document as a table row. Every text and control comes from the caller (translated). */
export type DocumentTableRow = {
  id: number | string
  fileName: string
  /** The file's type, for its icon: e.g. "application/pdf". */
  contentType: string
  /** Replaces the file-type icon, e.g. a lock on a document the viewer may not open. */
  icon?: ReactNode
  /** A second line under the name, e.g. the document type. */
  detail?: string
  /** The Status cell, e.g. a StatusBadge. */
  status: ReactNode
  /** The Uploaded On cell, e.g. a <time>. */
  uploadedOn: ReactNode
  /** The Action cell's buttons; each needs an accessible name that includes the file name. */
  actions: ReactNode
}

type DocumentTableProps = {
  /** Names the table for screen readers (a visually hidden caption). */
  caption: string
  columns: { document: string; status: string; uploadedOn: string; action: string }
  rows: readonly DocumentTableRow[]
  className?: string
}

/**
 * Documents as a table: Document, Status, Uploaded On and Action. A real table, so screen readers announce each
 * cell with its column; the document's name is each row's header. The buttons in the Action cell are reached with
 * Tab like any other. Where the table itself is narrow (a phone, or a narrow card) each document stacks as a block,
 * each cell under its column's name.
 */
export function DocumentTable({ caption, columns, rows, className }: DocumentTableProps) {
  return (
    <div className={`document-table-wrap${className ? ` ${className}` : ''}`}>
      <table className="document-table">
        <caption className="visually-hidden">{caption}</caption>
        <thead>
          <tr>
            <th scope="col">{columns.document}</th>
            <th scope="col">{columns.status}</th>
            <th scope="col">{columns.uploadedOn}</th>
            <th scope="col" className="document-table__action-head">
              {columns.action}
            </th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={row.id}>
              <th scope="row" className="document-table__document">
                <span className="document-table__file">
                  {row.icon ?? <FileTypeIcon contentType={row.contentType} />}
                  <span className="document-table__text">
                    <span className="document-table__name">{row.fileName}</span>
                    {row.detail ? <span className="document-table__detail">{row.detail}</span> : null}
                  </span>
                </span>
              </th>
              <td data-label={columns.status}>{row.status}</td>
              <td data-label={columns.uploadedOn}>{row.uploadedOn}</td>
              <td data-label={columns.action}>
                <div className="document-table__actions">{row.actions}</div>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
