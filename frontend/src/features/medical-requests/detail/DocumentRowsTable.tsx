import type { ReactNode } from 'react'
import { Download, Eye, Lock } from 'lucide-react'
import { StatusBadge, type StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { FileTypeIcon } from '../../../components/files/FileList.tsx'
import { formatFileSize } from '../../../components/files/fileSize.ts'
import '../../../components/files/DocumentTable.css'
import { dt } from './detailText.ts'
import { Moment } from './sharedCards.tsx'
import type { ViewableDocument } from './useDocumentViewer.tsx'

/** A button after View and Download on one row, e.g. Verify or Replace. Every text comes from the caller (translated). */
export type DocumentRowButton = {
  /** Unique within the row (React key). */
  id: string
  label: string
  /** The button's accessible name, naming the document, e.g. "Verify passport.pdf". */
  accessibleLabel: string
  icon?: ReactNode
  tone?: 'danger'
  onClick: () => void
}

/** A document the viewer can open: View and Download go through the audited content endpoint. */
export type ReadableDocumentRow = ViewableDocument & {
  documentType: string
  sizeBytes?: number
  uploadedBy: string | null
  uploadedAt: string
  final?: boolean
  restricted?: false
  /** Shown in the Status column, when the table has one. */
  badge?: { label: string; tone: StatusTone }
  /** More buttons after View and Download. */
  actions?: readonly DocumentRowButton[]
}

/** A clinical or clearance document the viewer can't open (M6, R3): only its type and time, with a lock. */
export type RestrictedDocumentRow = { documentType: string; uploadedAt: string; restricted: true }

export type DocumentRow = ReadableDocumentRow | RestrictedDocumentRow

export type DocumentRowGroup = {
  id: string
  /** A heading row above the group's documents, e.g. the stage and its count. */
  heading?: string
  rows: DocumentRow[]
}

type DocumentRowsTableProps = {
  /** Names the table for screen readers (a visually hidden caption). */
  caption: string
  groups: DocumentRowGroup[]
  /** The optional columns: a row number, the file's type ("PDF"), its size and a status badge. */
  columns: { number?: boolean; fileType?: boolean; size?: boolean; status?: boolean }
  /** Translated labels; `view` and `download` get the file name for the buttons' accessible names. */
  labels: {
    number: string
    name: string
    fileType: string
    size: string
    uploadedBy: string
    uploadDate: string
    actions: string
    /** The Status column's heading; needed only with `columns.status`. */
    status?: string
    restricted: string
    restrictedHint: string
    empty: string
    view: (name: string) => string
    download: (name: string) => string
  }
  onView: (document: ReadableDocumentRow) => void
  onDownload: (document: ReadableDocumentRow) => void
  className?: string
}

/** "PDF", "JPEG", "PNG"… from the file's type; the subtype when there is no better name. */
function fileTypeLabel(contentType: string): string {
  if (contentType === 'application/pdf') {
    return 'PDF'
  }
  const subtype = contentType.split('/')[1] ?? contentType
  return subtype.replace(/^x-/, '').toUpperCase()
}

/**
 * A request's documents as a table, optionally in groups with a heading row each. The name is each row's header; a
 * restricted row shows a lock and no buttons. A row may carry a status badge (with `columns.status`) and more buttons
 * after View and Download. The Action column is left out of print. Stacks where the table is narrow (DocumentTable.css).
 */
export function DocumentRowsTable({ caption, groups, columns, labels, onView, onDownload, className }: DocumentRowsTableProps) {
  const columnCount = 4 + (columns.number ? 1 : 0) + (columns.fileType ? 1 : 0) + (columns.size ? 1 : 0) + (columns.status ? 1 : 0)
  return (
    <div className="document-table-wrap">
      <table className={`document-table${className ? ` ${className}` : ''}`}>
        <caption className="visually-hidden">{caption}</caption>
        <thead>
          <tr>
            {columns.number ? <th scope="col">{labels.number}</th> : null}
            <th scope="col">{labels.name}</th>
            {columns.fileType ? <th scope="col">{labels.fileType}</th> : null}
            {columns.size ? <th scope="col">{labels.size}</th> : null}
            <th scope="col">{labels.uploadedBy}</th>
            <th scope="col">{labels.uploadDate}</th>
            {columns.status ? <th scope="col">{labels.status}</th> : null}
            <th scope="col" className="document-table__action-head print-hidden">
              {labels.actions}
            </th>
          </tr>
        </thead>
        {groups.map((group) => (
          <tbody key={group.id}>
            {group.heading ? (
              <tr className="document-table__group">
                <th scope="colgroup" colSpan={columnCount}>
                  {group.heading}
                </th>
              </tr>
            ) : null}
            {group.rows.map((document, index) => (
              <tr key={document.restricted ? `restricted-${group.id}-${index}` : document.id}>
                {columns.number ? <td data-label={labels.number}>{index + 1}</td> : null}
                <th scope="row" className="document-table__document">
                  <span className="document-table__file">
                    {document.restricted ? (
                      <Lock className="file-row__type" size={20} aria-hidden="true" />
                    ) : (
                      <FileTypeIcon contentType={document.contentType} />
                    )}
                    <span className="document-table__text">
                      <span className="document-table__name">
                        {document.restricted ? labels.restricted : document.fileName}
                        {!document.restricted && document.final ? (
                          <>
                            {' '}
                            <StatusBadge label={dt('overview.stageDocuments.final')} tone="info" />
                          </>
                        ) : null}
                      </span>
                      <span className="document-table__detail">
                        {document.restricted ? `${document.documentType} · ${labels.restrictedHint}` : document.documentType}
                      </span>
                    </span>
                  </span>
                </th>
                {columns.fileType ? (
                  <td data-label={labels.fileType}>{document.restricted ? labels.empty : fileTypeLabel(document.contentType)}</td>
                ) : null}
                {columns.size ? (
                  <td data-label={labels.size}>
                    {document.restricted || document.sizeBytes === undefined ? labels.empty : formatFileSize(document.sizeBytes)}
                  </td>
                ) : null}
                <td data-label={labels.uploadedBy}>{(!document.restricted && document.uploadedBy) || labels.empty}</td>
                <td data-label={labels.uploadDate}>
                  <Moment at={document.uploadedAt} />
                </td>
                {columns.status ? (
                  <td data-label={labels.status}>
                    {!document.restricted && document.badge ? <StatusBadge label={document.badge.label} tone={document.badge.tone} /> : labels.empty}
                  </td>
                ) : null}
                <td data-label={labels.actions} className="print-hidden">
                  {document.restricted ? null : (
                    <div className="document-table__actions">
                      <button
                        type="button"
                        className="button button--small"
                        onClick={() => onView(document)}
                        aria-label={labels.view(document.fileName)}
                      >
                        <Eye size={14} aria-hidden="true" />
                        {dt('overview.documents.viewShort')}
                      </button>
                      <button
                        type="button"
                        className="button button--small"
                        onClick={() => onDownload(document)}
                        aria-label={labels.download(document.fileName)}
                      >
                        <Download size={14} aria-hidden="true" />
                        {dt('overview.documents.downloadShort')}
                      </button>
                      {(document.actions ?? []).map((action) => (
                        <button
                          key={action.id}
                          type="button"
                          className={`button button--small${action.tone === 'danger' ? ' button--danger' : ''}`}
                          onClick={action.onClick}
                          aria-label={action.accessibleLabel}
                        >
                          {action.icon}
                          {action.label}
                        </button>
                      ))}
                    </div>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        ))}
      </table>
    </div>
  )
}
