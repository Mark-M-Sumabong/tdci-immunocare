import { useId, useState, type ReactNode } from 'react'
import { Check, CircleAlert, ClipboardCheck, ClipboardList, FileText, ListTodo, RefreshCw, ShieldCheck, Upload, X } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { SectionFailed as SharedSectionFailed } from '../../../components/feedback/SectionFailed.tsx'
import { StatusBadge, type StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { SuccessBanner } from '../../../components/feedback/SuccessBanner.tsx'
import '../../../components/files/DocumentTable.css'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type {
  DocumentRequirement,
  DocumentsTabSection,
  DocumentsTabSectionData,
  DocumentsTabSections,
  DocumentsTabSectionType,
  DocumentStage,
  MissingPendingKind,
  MissingPendingRow,
  RequestAction,
  UploadedDocument,
  VerificationRow,
} from '../types/requestDetail.ts'
import { dt } from './detailText.ts'
import { DocumentFileDialog, type FileDialogMode } from './DocumentFileDialog.tsx'
import { ApplicabilityDialog, RejectDocumentDialog, VerifyDocumentDialog, type ReviewTarget } from './DocumentReviewDialogs.tsx'
import { docText, documentBadge, noteText, remarkText, verificationBadge } from './documentReviewText.ts'
import { DocumentRowsTable, type DocumentRowButton, type DocumentRowGroup, type ReadableDocumentRow } from './DocumentRowsTable.tsx'
import { RequirementChecklist } from './RequirementChecklist.tsx'
import { Moment, NextActionCard, TimelineCard } from './sharedCards.tsx'
import { useDocumentViewer } from './useDocumentViewer.tsx'
import type { LoadState } from './useRequestDetail.ts'

type DocumentsTabProps = {
  requestId: number
  requestNumber: string
  state: LoadState<DocumentsTabSections>
  onRetry: () => void
  service: RequestDetailService
  /** Superseded documents are listed (Show history). */
  history: boolean
  onHistoryChange: (history: boolean) => void
  /** The frame allows Upload Document now: the tab's Upload also offers the stage's other document types. */
  stageUpload: boolean
  /** The viewer's allowed actions, for the Next Action card (as on the Overview). */
  actions: RequestAction[]
  onAction: (action: RequestAction) => void
  onCreateRequest?: () => void
  /** After an action or a conflict: the page loads the frame and this tab again, keeping them on screen. */
  onChanged: () => void
}

type OpenDialog =
  | { kind: 'verify'; document: ReviewTarget }
  | { kind: 'reject'; document: ReviewTarget }
  | { kind: 'applicability'; requirement: DocumentRequirement }
  | { kind: 'file'; mode: FileDialogMode }

type DoneKey = 'verified' | 'rejected' | 'replaced' | 'applicability' | 'uploaded'

const stageName = (stage: DocumentStage) => dt(`overview.stageDocuments.stage.${stage}`)

const KIND_TONES: Record<MissingPendingKind, StatusTone> = {
  Missing: 'danger',
  ToBeConfirmed: 'info',
  PendingReview: 'warning',
  Rejected: 'danger',
}

/** The section of a type, when it was built; `null` when absent or failed (the failed one shows its own message). */
function sectionOf<T extends DocumentsTabSectionType>(sections: DocumentsTabSection[], type: T): DocumentsTabSectionData[T] | null {
  const section = sections.find((s) => s.type === type)
  return section && !section.error ? (section.data as DocumentsTabSectionData[T]) : null
}

/**
 * The Documents tab (medical-request-detail.md, section 14): the request's requirements, its documents by stage with
 * their verification, what is missing or waiting, the compliance notes, and the Overview's timeline and Next Action
 * beside them. Each section renders on its own; one that failed on the server says so and the others still show.
 * Every button comes from the API's `allowedActions`, so this screen never decides who may verify, reject or upload.
 * Metadata only: View and Download go through the audited content endpoint.
 */
export function DocumentsTab(props: DocumentsTabProps) {
  const { requestId, state, onRetry, service } = props
  const viewer = useDocumentViewer(requestId, service)
  const [open, setOpen] = useState<OpenDialog | null>(null)
  const [done, setDone] = useState<{ key: DoneKey; at: number } | null>(null)

  if (state.kind === 'loading') {
    return (
      <p className="request-detail__status" role="status">
        {docText('loading')}
      </p>
    )
  }
  if (state.kind !== 'loaded') {
    const message =
      state.kind === 'not-found' ? dt('problems.notFound') : state.kind === 'forbidden' ? dt('problems.forbidden') : docText('loadFailed', { message: state.message })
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

  const { sections, allowedActions } = state.value
  const checklist = sectionOf(sections, 'requiredDocumentsChecklist')
  const uploads = sectionOf(sections, 'uploadedDocuments')
  const requirements = checklist?.requirements ?? []
  const documents = uploads?.documents ?? []

  const target = (document: { id: number; fileName: string; documentType: string; version: number }): ReviewTarget => ({
    id: document.id,
    fileName: document.fileName,
    documentType: document.documentType,
    version: document.version,
  })
  const uploadMode = (preferredTypeId?: number): FileDialogMode => ({
    kind: 'upload',
    requirements: requirements
      .filter((r) => r.allowedActions.includes('upload'))
      // Missing means needed and not met: an Optional or not-applying requirement is never "missing".
      .map((r) => ({
        documentTypeId: r.documentTypeId,
        documentType: r.documentType,
        missing: !r.met && r.level !== 'Optional' && r.applicability === 'Applies',
      })),
    stageUpload: props.stageUpload,
    preferredTypeId,
  })
  const finish = (key: DoneKey) => {
    setOpen(null)
    setDone({ key, at: Date.now() })
    props.onChanged()
  }
  const canUpload = allowedActions.includes('upload')

  const rendered: Record<DocumentsTabSectionType, ReactNode> = {
    requiredDocumentsChecklist: (
      <ChecklistPanel
        key="checklist"
        section={checklist}
        onUpload={(requirement) => setOpen({ kind: 'file', mode: uploadMode(requirement.documentTypeId) })}
        onSetApplicability={(requirement) => setOpen({ kind: 'applicability', requirement })}
      />
    ),
    uploadedDocuments: (
      <Panel
        key="uploads"
        title={docText('uploads.title')}
        icon={<FileText size={18} aria-hidden="true" />}
        action={
          canUpload ? (
            <button type="button" className="button button--small print-hidden" onClick={() => setOpen({ kind: 'file', mode: uploadMode() })}>
              <Upload size={14} aria-hidden="true" />
              {docText('uploads.upload')}
            </button>
          ) : undefined
        }
      >
        {uploads ? (
          <div className="request-details__documents-body">
            {uploads.supersededCount > 0 ? (
              <label className="documents-tab__history print-hidden">
                <input type="checkbox" checked={props.history} onChange={(event) => props.onHistoryChange(event.target.checked)} />
                {docText('uploads.showHistory', { count: uploads.supersededCount })}
              </label>
            ) : null}
            {documents.length === 0 ? (
              <p className="request-overview__empty">{docText('uploads.none')}</p>
            ) : (
              <DocumentRowsTable
                caption={docText('uploads.tableLabel')}
                className="documents-tab__table"
                groups={groupByStage(documents, (document) => rowButtons(document, setOpen, target))}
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
            )}
            {viewer.downloadError ? (
              <p className="request-overview__error" role="alert">
                {viewer.downloadError}
              </p>
            ) : null}
          </div>
        ) : (
          <SectionFailed />
        )}
        {viewer.dialog}
      </Panel>
    ),
    documentVerification: <VerificationPanel key="verification" rows={sectionOf(sections, 'documentVerification')?.rows ?? null} />,
    missingPendingDocuments: (
      <MissingPendingPanel
        key="missing"
        rows={sectionOf(sections, 'missingPendingDocuments')?.rows ?? null}
        resolve={(row) => {
          const document = row.attachmentId === undefined ? undefined : documents.find((d) => d.id === row.attachmentId)
          const requirement = row.requirementId === undefined ? undefined : requirements.find((r) => r.id === row.requirementId)
          switch (row.resolve) {
            case 'upload':
              return requirement ? [{ id: 'upload', action: () => setOpen({ kind: 'file', mode: uploadMode(requirement.documentTypeId) }) }] : []
            case 'set-applicability':
              return requirement ? [{ id: 'setApplicability', action: () => setOpen({ kind: 'applicability', requirement }) }] : []
            case 'review':
              return document
                ? [
                    { id: 'verify', action: () => setOpen({ kind: 'verify', document: target(document) }) },
                    { id: 'reject', action: () => setOpen({ kind: 'reject', document: target(document) }), danger: true },
                  ]
                : []
            case 'replace':
              return document ? [{ id: 'replace', action: () => setOpen({ kind: 'file', mode: { kind: 'replace', document: target(document) } }) }] : []
            default:
              return []
          }
        }}
      />
    ),
    complianceNotes: <NotesPanel key="notes" notes={sectionOf(sections, 'complianceNotes')?.notes ?? null} />,
    workflowTimeline: (() => {
      const timeline = sectionOf(sections, 'workflowTimeline')
      return timeline ? <TimelineCard key="timeline" timeline={timeline.timeline} /> : <FailedPanel key="timeline" title={dt('overview.timeline.title')} />
    })(),
    nextAction: (() => {
      const next = sectionOf(sections, 'nextAction')
      return next ? (
        <NextActionCard key="next" nextAction={next} actions={props.actions} onAction={props.onAction} onCreateRequest={props.onCreateRequest} />
      ) : (
        <FailedPanel key="next" title={dt('overview.nextAction.title')} />
      )
    })(),
  }
  const SIDE: readonly DocumentsTabSectionType[] = ['workflowTimeline', 'nextAction']
  const present = sections.map((section) => section.type)

  const dialogProps = { requestId, service, onClose: () => setOpen(null), onChanged: props.onChanged }
  return (
    <div className="request-details documents-tab" aria-label={docText('columnsLabel')} role="group">
      <div className="request-details__main">
        {done ? (
          <div className="print-hidden" key={done.at}>
            <SuccessBanner title={docText(`done.${done.key}`)} headingLevel={3} />
          </div>
        ) : null}
        {present.filter((type) => !SIDE.includes(type)).map((type) => rendered[type])}
      </div>
      <div className="request-details__side">{present.filter((type) => SIDE.includes(type)).map((type) => rendered[type])}</div>

      {open?.kind === 'verify' ? <VerifyDocumentDialog {...dialogProps} document={open.document} onDone={() => finish('verified')} /> : null}
      {open?.kind === 'reject' ? <RejectDocumentDialog {...dialogProps} document={open.document} onDone={() => finish('rejected')} /> : null}
      {open?.kind === 'applicability' ? (
        <ApplicabilityDialog {...dialogProps} requirement={open.requirement} onDone={() => finish('applicability')} />
      ) : null}
      {open?.kind === 'file' ? (
        <DocumentFileDialog
          {...dialogProps}
          requestNumber={props.requestNumber}
          mode={open.mode}
          onDone={() => finish(open.mode.kind === 'replace' ? 'replaced' : 'uploaded')}
        />
      ) : null}
    </div>
  )
}

/** Verify, Reject and Replace, each only when the API allows it on this row. */
function rowButtons(
  document: UploadedDocument,
  setOpen: (dialog: OpenDialog) => void,
  target: (document: UploadedDocument) => ReviewTarget,
): DocumentRowButton[] {
  const named = (key: string) => docText(`rowActions.${key}Named`, { name: document.fileName })
  const buttons: DocumentRowButton[] = []
  if (document.allowedActions.includes('verify')) {
    buttons.push({
      id: 'verify',
      label: docText('rowActions.verify'),
      accessibleLabel: named('verify'),
      icon: <Check size={14} aria-hidden="true" />,
      onClick: () => setOpen({ kind: 'verify', document: target(document) }),
    })
  }
  if (document.allowedActions.includes('reject')) {
    buttons.push({
      id: 'reject',
      label: docText('rowActions.reject'),
      accessibleLabel: named('reject'),
      icon: <X size={14} aria-hidden="true" />,
      tone: 'danger',
      onClick: () => setOpen({ kind: 'reject', document: target(document) }),
    })
  }
  if (document.allowedActions.includes('replace')) {
    buttons.push({
      id: 'replace',
      label: docText('rowActions.replace'),
      accessibleLabel: named('replace'),
      icon: <RefreshCw size={14} aria-hidden="true" />,
      onClick: () => setOpen({ kind: 'file', mode: { kind: 'replace', document: target(document) } }),
    })
  }
  return buttons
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

function SectionFailed() {
  return <SharedSectionFailed message={docText('sectionFailed')} />
}

function FailedPanel({ title }: { title: string }) {
  return (
    <Panel title={title}>
      <SectionFailed />
    </Panel>
  )
}

type ChecklistPanelProps = {
  section: { purpose: string; requirements: DocumentRequirement[] } | null
  onUpload: (requirement: DocumentRequirement) => void
  onSetApplicability: (requirement: DocumentRequirement) => void
}

function ChecklistPanel({ section, onUpload, onSetApplicability }: ChecklistPanelProps) {
  const headingId = useId()
  return (
    <Panel title={docText('checklistSection.title')} icon={<ClipboardList size={18} aria-hidden="true" />}>
      {!section ? (
        <SectionFailed />
      ) : section.requirements.length === 0 ? (
        <p className="request-overview__empty">{docText('checklistSection.none')}</p>
      ) : (
        <>
          <p id={headingId} className="documents-tab__intro">
            {docText('checklistSection.purpose', { purpose: section.purpose })}
          </p>
          <RequirementChecklist
            requirements={section.requirements}
            labelledBy={headingId}
            renderActions={(requirement) => (
              <span className="document-table__actions print-hidden">
                {requirement.allowedActions.includes('upload') ? (
                  <button
                    type="button"
                    className="button button--small"
                    onClick={() => onUpload(requirement)}
                    aria-label={docText('rowActions.uploadNamed', { name: requirement.documentType })}
                  >
                    <Upload size={14} aria-hidden="true" />
                    {docText('rowActions.upload')}
                  </button>
                ) : null}
                {requirement.allowedActions.includes('set-applicability') ? (
                  <button
                    type="button"
                    className="button button--small"
                    onClick={() => onSetApplicability(requirement)}
                    aria-label={docText('rowActions.setApplicabilityNamed', { name: requirement.documentType })}
                  >
                    {docText('rowActions.setApplicability')}
                  </button>
                ) : null}
              </span>
            )}
          />
        </>
      )}
    </Panel>
  )
}

/** The review of each document submitted with the request: status, who and when (never a note or a reason text). */
function VerificationPanel({ rows }: { rows: VerificationRow[] | null }) {
  const label = (key: string) => docText(`verificationSection.${key}`)
  return (
    <Panel title={label('title')} icon={<ShieldCheck size={18} aria-hidden="true" />}>
      {!rows ? (
        <SectionFailed />
      ) : rows.length === 0 ? (
        <p className="request-overview__empty">{label('none')}</p>
      ) : (
        <div className="document-table-wrap">
          <table className="document-table documents-tab__table">
            <caption className="visually-hidden">{label('tableLabel')}</caption>
            <thead>
              <tr>
                <th scope="col">{label('document')}</th>
                <th scope="col">{label('status')}</th>
                <th scope="col">{label('reviewedBy')}</th>
                <th scope="col">{label('reviewedAt')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => {
                const badge = verificationBadge(row.status)
                return (
                  <tr key={row.attachmentId}>
                    <th scope="row" className="document-table__document">
                      <span className="document-table__text">
                        <span className="document-table__name">{row.fileName}</span>
                        <span className="document-table__detail">{row.documentType}</span>
                      </span>
                    </th>
                    <td data-label={label('status')}>
                      <StatusBadge label={badge.label} tone={badge.tone} />
                    </td>
                    <td data-label={label('reviewedBy')}>{row.backfilled ? label('backfilled') : (row.reviewedBy ?? docText('empty'))}</td>
                    <td data-label={label('reviewedAt')}>{row.reviewedAt ? <Moment at={row.reviewedAt} /> : docText('empty')}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </Panel>
  )
}

type ResolveButton = { id: 'upload' | 'setApplicability' | 'verify' | 'reject' | 'replace'; action: () => void; danger?: boolean }

function MissingPendingPanel({ rows, resolve }: { rows: MissingPendingRow[] | null; resolve: (row: MissingPendingRow) => ResolveButton[] }) {
  const label = (key: string, options?: Record<string, unknown>) => docText(`missingSection.${key}`, options)
  return (
    <Panel title={label('title')} icon={<ListTodo size={18} aria-hidden="true" />}>
      {!rows ? (
        <SectionFailed />
      ) : rows.length === 0 ? (
        <p className="request-overview__empty">{label('none')}</p>
      ) : (
        <div className="document-table-wrap">
          <table className="document-table documents-tab__table">
            <caption className="visually-hidden">{label('tableLabel')}</caption>
            <thead>
              <tr>
                <th scope="col">{label('document')}</th>
                <th scope="col">{label('kindHeading')}</th>
                <th scope="col">{label('remark')}</th>
                <th scope="col" className="document-table__action-head print-hidden">
                  {label('action')}
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => {
                const buttons = resolve(row)
                return (
                  <tr key={`${row.kind}-${row.attachmentId ?? row.requirementId ?? row.documentTypeId}`}>
                    <th scope="row" className="document-table__document">
                      <span className="document-table__name">{row.documentType}</span>
                    </th>
                    <td data-label={label('kindHeading')}>
                      <StatusBadge label={label(`kind.${row.kind}`)} tone={KIND_TONES[row.kind]} />
                    </td>
                    <td data-label={label('remark')}>{remarkText(row.remark)}</td>
                    <td data-label={label('action')} className="print-hidden">
                      {buttons.length > 0 ? (
                        <div className="document-table__actions">
                          {buttons.map((button) => (
                            <button
                              key={button.id}
                              type="button"
                              className={`button button--small${button.danger ? ' button--danger' : ''}`}
                              onClick={button.action}
                              aria-label={docText(`rowActions.${button.id}Named`, { name: row.documentType })}
                            >
                              {docText(`rowActions.${button.id}`)}
                            </button>
                          ))}
                        </div>
                      ) : null}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </Panel>
  )
}

function NotesPanel({ notes }: { notes: { key: string; params?: Record<string, string | number> | null }[] | null }) {
  return (
    <Panel title={docText('notesSection.title')} icon={<ClipboardCheck size={18} aria-hidden="true" />}>
      {!notes ? (
        <SectionFailed />
      ) : notes.length === 0 ? (
        <p className="request-overview__empty">{docText('notesSection.none')}</p>
      ) : (
        <ul className="documents-tab__notes">
          {notes.map((note, index) => (
            <li key={`${note.key}-${index}`}>{noteText(note)}</li>
          ))}
        </ul>
      )}
    </Panel>
  )
}
