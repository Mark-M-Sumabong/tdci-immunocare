import '../../../components/files/DocumentTable.css'
import type { DocumentStage, UploadedDocument } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'
import { DocumentRowsTable, type DocumentRowButton, type DocumentRowGroup, type ReadableDocumentRow } from './DocumentRowsTable.tsx'
import { docText, documentBadge } from './documentReviewText.ts'
import type { DocumentViewer } from './useDocumentViewer.tsx'

const stageName = (stage: DocumentStage) => dt(`overview.stageDocuments.stage.${stage}`)

type UploadedDocumentsTableProps = {
  documents: UploadedDocument[]
  viewer: DocumentViewer
  /** More buttons after View and Download, as the API allows them; none unless given. */
  buttons?: (document: UploadedDocument) => DocumentRowButton[]
}

/** A request's documents by stage, with their verification and View and Download: the Documents tab's and the Approvals preview's. */
export function UploadedDocumentsTable({ documents, viewer, buttons = () => [] }: UploadedDocumentsTableProps) {
  return (
    <DocumentRowsTable
      caption={docText('uploads.tableLabel')}
      className="documents-tab__table"
      groups={groupByStage(documents, buttons)}
      columns={{ size: true, status: true }}
      labels={{
        number: '',
        name: docText('uploads.name'),
        fileType: '',
        size: docText('uploads.size'),
        uploadedBy: docText('uploads.uploadedBy'),
        uploadDate: docText('uploads.uploadDate'),
        actions: docText('uploads.actions'),
        status: docText('uploads.status'),
        restricted: '',
        restrictedHint: '',
        empty: docText('empty'),
        view: (name) => docText('uploads.view', { name }),
        download: (name) => docText('uploads.download', { name }),
      }}
      onView={(document) => viewer.view(document)}
      onDownload={(document) => void viewer.download(document)}
    />
  )
}

/** One group per stage that has documents, in the API's order (workflow order, then upload order). */
function groupByStage(documents: UploadedDocument[], buttons: (document: UploadedDocument) => DocumentRowButton[]): DocumentRowGroup[] {
  const groups: { stage: DocumentStage; rows: ReadableDocumentRow[] }[] = []
  for (const document of documents) {
    const row: ReadableDocumentRow = {
      id: document.id,
      fileName: document.fileName,
      contentType: document.contentType,
      documentType: document.documentType,
      sizeBytes: document.sizeBytes,
      uploadedBy: document.uploadedBy,
      uploadedAt: document.uploadedAt,
      final: document.final,
      badge: documentBadge(document.badge),
      actions: buttons(document),
    }
    const last = groups.at(-1)
    if (last?.stage === document.stage) {
      last.rows.push(row)
    } else {
      groups.push({ stage: document.stage, rows: [row] })
    }
  }
  return groups.map(({ stage, rows }) => ({ id: stage, heading: docText('uploads.stageHeading', { stage: stageName(stage), count: rows.length }), rows }))
}
