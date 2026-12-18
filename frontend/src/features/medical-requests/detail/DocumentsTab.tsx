import { CircleAlert, FileText, FolderOpen, Upload } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { KeyValueCard } from '../../../components/layout/KeyValueCard.tsx'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { DocumentStage, DocumentsTab as DocumentsData, RequestDocument } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'
import { DocumentRowsTable, type DocumentRowGroup } from './DocumentRowsTable.tsx'
import { Moment } from './sharedCards.tsx'
import { useDocumentViewer } from './useDocumentViewer.tsx'
import type { LoadState } from './useRequestDetail.ts'

type DocumentsTabProps = {
  requestId: number
  state: LoadState<DocumentsData>
  onRetry: () => void
  service: RequestDetailService
  /** The frame allows Upload Document now (Q4); the button opens the page's Upload Document dialog. */
  canUpload: boolean
  onUpload: () => void
}

const text = (key: string, options?: Record<string, unknown>) => dt(`documentsTab.${key}`, options)
const stageName = (stage: DocumentStage) => dt(`overview.stageDocuments.stage.${stage}`)

/** Q2: one group per stage that has documents, in the API's order (workflow order, then upload order). */
function groupByStage(documents: RequestDocument[]): DocumentRowGroup[] {
  const groups: { stage: DocumentStage; rows: RequestDocument[] }[] = []
  for (const document of documents) {
    const last = groups.at(-1)
    if (last?.stage === document.stage) {
      last.rows.push(document)
    } else {
      groups.push({ stage: document.stage, rows: [document] })
    }
  }
  return groups.map(({ stage, rows }) => ({
    id: stage,
    heading: text('stageHeading', { stage: stageName(stage), count: rows.length }),
    rows,
  }))
}

/**
 * The Documents tab (docs/architecture/medical-request-documents-tab.md): every document of the request, grouped by
 * stage, and the Document Summary beside it. One column on narrow screens and in print. Metadata only: View and
 * Download go through the audited content endpoint, and a restricted document has neither.
 */
export function DocumentsTab({ requestId, state, onRetry, service, canUpload, onUpload }: DocumentsTabProps) {
  const viewer = useDocumentViewer(requestId, service)
  if (state.kind === 'loading') {
    return (
      <p className="request-detail__status" role="status">
        {text('loading')}
      </p>
    )
  }
  if (state.kind !== 'loaded') {
    const message =
      state.kind === 'not-found'
        ? dt('problems.notFound')
        : state.kind === 'forbidden'
          ? dt('problems.forbidden')
          : text('loadFailed', { message: state.message })
    return (
      <div className="request-detail__problem" role="alert">
        <CircleAlert size={18} aria-hidden="true" />
        <p>{message}</p>
        {state.kind === 'error' ? (
          <button type="button" className="button button--small" onClick={onRetry}>
            {dt('problems.retry')}
          </button>
        ) : null}
      </div>
    )
  }

  const { documents, summary } = state.value
  return (
    <div className="request-details documents-tab" aria-label={text('columnsLabel')} role="group">
      <div className="request-details__main">
        <Panel
          title={text('title')}
          icon={<FileText size={18} aria-hidden="true" />}
          action={
            canUpload ? (
              <button type="button" className="button button--small print-hidden" onClick={onUpload}>
                <Upload size={14} aria-hidden="true" />
                {text('upload')}
              </button>
            ) : undefined
          }
        >
          <div className="request-details__documents-body">
            {documents.length === 0 ? (
              <p className="request-overview__empty">{text('none')}</p>
            ) : (
              <DocumentRowsTable
                caption={text('tableLabel')}
                className="documents-tab__table"
                groups={groupByStage(documents)}
                columns={{ size: true }}
                labels={{
                  number: '',
                  name: text('name'),
                  fileType: '',
                  size: text('size'),
                  uploadedBy: text('uploadedBy'),
                  uploadDate: text('uploadDate'),
                  actions: text('actions'),
                  restricted: text('restricted'),
                  restrictedHint: text('restrictedHint'),
                  empty: text('empty'),
                  view: (name) => text('view', { name }),
                  download: (name) => text('download', { name }),
                }}
                onView={(document) => viewer.view(document)}
                onDownload={(document) => void viewer.download(document)}
              />
            )}
            {viewer.downloadError ? (
              <p className="request-overview__error" role="alert">
                {viewer.downloadError}
              </p>
            ) : null}
          </div>
          {viewer.dialog}
        </Panel>
      </div>
      <div className="request-details__side">
        <SummaryCard summary={summary} />
      </div>
    </div>
  )
}

/** Q7: the totals, per stage, final, restricted for this viewer, and the last upload. */
function SummaryCard({ summary }: { summary: DocumentsData['summary'] }) {
  const label = (key: string) => text(`summary.${key}`)
  return (
    <KeyValueCard
      title={label('title')}
      titleIcon={<FolderOpen size={18} aria-hidden="true" />}
      rows={[
        { id: 'total', label: label('total'), value: String(summary.total) },
        {
          id: 'by-stage',
          label: label('byStage'),
          value:
            summary.byStage.length > 0 ? (
              <ul className="documents-tab__stages">
                {summary.byStage.map(({ stage, count }) => (
                  <li key={stage}>
                    <span>{stageName(stage)}</span>
                    <span className="documents-tab__count">{count}</span>
                  </li>
                ))}
              </ul>
            ) : null,
        },
        { id: 'final', label: label('final'), value: String(summary.final) },
        { id: 'restricted', label: label('restricted'), value: String(summary.restricted) },
        { id: 'last-upload', label: label('lastUpload'), value: summary.lastUploadedAt ? <Moment at={summary.lastUploadedAt} /> : null },
      ]}
    />
  )
}
