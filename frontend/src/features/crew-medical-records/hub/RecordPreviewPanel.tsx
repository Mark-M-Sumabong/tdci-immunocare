import { ExternalLink } from 'lucide-react'
import { useState } from 'react'
import { DetailPanel } from '../../../components/DetailPanel.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { InitialsAvatar } from '../../../components/layout/EntitySummaryStrip.tsx'
import { FilterTabs } from '../../../components/navigation/FilterTabs.tsx'
import { appPaths } from '../../../routes/appRoute.ts'
import { formatDate } from '../../../utils/format.ts'
import { formatMoment } from '../../medical-requests/create/format.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import { crewInitials } from '../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import type { RecordPreviewService } from '../services/recordPreview.ts'
import { PREVIEW_TABS, type CrewRecordRow, type OpenRecordUpdate, type RecordPreview, type RecordPreviewTab } from '../types.ts'
import type { CloseUpdate } from './CloseUpdateDialog.tsx'
import { LaterButton } from './LaterButton.tsx'
import { AttachmentsList, CertificatesList, ExaminationsList, HistoryList } from './RecordPreviewSections.tsx'
import type { RecordRights } from './recordRights.ts'
import { codeText, COMPLIANCE_TONES, ht, MEDICAL_STATUS_TONES, rt, vesselText } from './recordsText.ts'
import { useRecordFileViewer } from './useRecordFileViewer.tsx'

type RecordPreviewPanelProps = {
  crewId: number
  /** The table's row, shown while the preview loads; null when the crew member isn't on the page. */
  row: CrewRecordRow | null
  rights: RecordRights
  service: RecordPreviewService
  /** Goes up when the record changed, to load it again. */
  version: number
  onClose: () => void
  onRequestUpdate: (crew: CrewRecordRow) => void
  onRequestRenewal: (crewId: number) => void
  onCloseUpdate: (close: CloseUpdate) => void
  onSetReview: (crew: CrewRecordRow, review: RecordPreview['nextReview']) => void
}

/** The side preview (section 4), beside the table on wide screens and a drawer on small ones. */
export function RecordPreviewPanel(props: RecordPreviewPanelProps) {
  const [tab, setTab] = useState<RecordPreviewTab>('certificates')
  // Another crew member starts empty: one person's record never stands under another's name.
  return <Preview key={props.crewId} {...props} tab={tab} onTab={setTab} />
}

function Preview({ crewId, row, rights, service, version, onClose, onRequestUpdate, onRequestRenewal, onCloseUpdate, onSetReview, tab, onTab }: RecordPreviewPanelProps & { tab: RecordPreviewTab; onTab: (tab: RecordPreviewTab) => void }) {
  const { value, busy, error, retry } = useKept(`${tab}-${version}`, (signal) => service.get(crewId, tab, signal))
  const files = useRecordFileViewer(crewId, service)
  const crew = value?.crew ?? row
  const update = value?.updateRequest ?? null
  const review = value?.nextReview ?? null
  // Who may not prepare record updates keeps the wizard's update mode.
  const updatePath = rights.startUpdate ? appPaths.crewRecordUpdateNew({ crewId }) : appPaths.crewRecordNew({ mode: 'update', crewId })
  return (
    <DetailPanel
      title={crew?.name ?? ht('preview.title')}
      onClose={onClose}
      closeLabel={ht('preview.close')}
      className="hub__preview print-hidden"
      actions={
        <>
          <a className="button button--primary" href={appPaths.crewRecord(crewId)} onClick={(event) => followLink(event, appPaths.crewRecord(crewId))}>
            <ExternalLink size={16} aria-hidden="true" />
            {ht('preview.openFull')}
          </a>
          {(rights.startUpdate || rights.create) && crew ? (
            crew.medicalStatus === 'no-record' && !rights.startUpdate ? (
              <LaterButton why={ht('actions.noRecord')}>{ht('preview.updateRecord')}</LaterButton>
            ) : (
              <a className="button" href={updatePath} onClick={(event) => followLink(event, updatePath)}>
                {ht('preview.updateRecord')}
              </a>
            )
          ) : null}
          {rights.createRequest ? (
            <button type="button" className="button" onClick={() => onRequestRenewal(crewId)}>
              {ht('preview.requestRenewal')}
            </button>
          ) : null}
          {crew && ((rights.requestUpdate && !rights.startUpdate) || rights.summary || rights.createClearance) ? (
            <details className="records__more">
              <summary className="button">{ht('preview.more')}</summary>
              <div className="records__more-list">
                {/* Update Record opens the same page for those who prepare updates. */}
                {rights.requestUpdate && !rights.startUpdate ? (
                  crew.updateRequested ? (
                    <LaterButton why={ht('actions.alreadyRequested')}>{ht('actions.requestUpdate')}</LaterButton>
                  ) : (
                    <button type="button" className="button" onClick={() => onRequestUpdate(crew)}>
                      {ht('actions.requestUpdate')}
                    </button>
                  )
                ) : null}
                {rights.summary ? (
                  <a className="button" href={appPaths.crewSummaryNew(crewId)} onClick={(event) => followLink(event, appPaths.crewSummaryNew(crewId))}>
                    {ht('actions.summary')}
                  </a>
                ) : null}
                {rights.createClearance ? (
                  <a className="button" href={appPaths.crewClearanceNew(crewId)} onClick={(event) => followLink(event, appPaths.crewClearanceNew(crewId))}>
                    {ht('actions.clearance')}
                  </a>
                ) : null}
              </div>
            </details>
          ) : null}
        </>
      }
    >
      {crew ? (
        <section className="hub__preview-crew">
          <InitialsAvatar initials={crewInitials(crew.name)} size={44} />
          <div className="hub__stack">
            <span className="hub__muted">{ht('preview.crewId', { id: crew.employeeNumber })}</span>
            <span>{crew.rank}</span>
            <span className="hub__muted">{vesselText(crew.vessel)}</span>
            <span className="records__badges">
              <StatusBadge
                label={codeText('medicalStatus', crew.medicalStatus)}
                tone={MEDICAL_STATUS_TONES[crew.medicalStatus] ?? 'neutral'}
                prefix={ht('preview.statusPrefix')}
              />
              <StatusBadge label={codeText('compliance', crew.compliance)} tone={COMPLIANCE_TONES[crew.compliance] ?? 'neutral'} prefix={ht('preview.compliancePrefix')} />
            </span>
          </div>
        </section>
      ) : null}
      {crew?.updatePending ? <p className="hub__muted">{ht('preview.updatePending')}</p> : null}
      {value && crew && (review?.date || rights.edit) ? (
        <p className="records__review">
          {review?.date ? ht('preview.nextReview', { date: formatDate(review.date) }) : ht('preview.noNextReview')}{' '}
          {review?.due ? <StatusBadge label={ht('table.reviewDue')} tone="warning" /> : null}
          {rights.edit ? (
            <button type="button" className="button button--small" onClick={() => onSetReview(crew, review)}>
              {rt('actions.update.complete.setReview')}
            </button>
          ) : null}
        </p>
      ) : null}
      {update ? <UpdateNotice update={update} canFulfil={rights.edit} onClose={onCloseUpdate} /> : null}
      <FilterTabs
        className="hub__preview-tabs"
        label={ht('preview.tabsLabel')}
        activeId={tab}
        tabs={PREVIEW_TABS.map((id) => ({ id, label: ht(`preview.tabs.${id}`) }))}
        onChange={onTab}
      />
      <div className="hub__preview-sections" aria-busy={busy}>
        {error ? (
          <InfoCallout tone="danger">
            <p>{ht('preview.loadFailed', { message: error })}</p>
            <button type="button" className="button button--small" onClick={retry}>
              {rt('retry')}
            </button>
          </InfoCallout>
        ) : busy || !value ? (
          <p role="status">{ht('preview.loading')}</p>
        ) : (
          <Section preview={value} requestLinks={rights.viewRequests} onView={files.view} />
        )}
        {files.error ? (
          <p className="hub__problem" role="alert">
            {files.error}
          </p>
        ) : null}
      </div>
      {files.dialog}
    </DetailPanel>
  )
}

/** The answer holds only the asked tab. */
function Section({ preview, requestLinks, onView }: { preview: RecordPreview; requestLinks: boolean; onView: ReturnType<typeof useRecordFileViewer>['view'] }) {
  if (preview.certificates) return <CertificatesList certificates={preview.certificates} onView={onView} />
  if (preview.history) return <HistoryList tab={preview.history} />
  if (preview.examinations) return <ExaminationsList tab={preview.examinations} requestLinks={requestLinks} />
  return preview.attachments ? <AttachmentsList tab={preview.attachments} onView={onView} /> : null
}

function UpdateNotice({ update, canFulfil, onClose }: { update: OpenRecordUpdate; canFulfil: boolean; onClose: (close: CloseUpdate) => void }) {
  return (
    <InfoCallout tone="info" title={ht('update.open')}>
      <p>
        {ht('update.openText', { reason: update.reasonName, assignee: update.assigneeName, by: update.requestedByName, date: formatMoment(update.requestedAt) })}
        {update.dueDate ? ` ${ht('update.due', { date: formatDate(update.dueDate) })}` : null}
      </p>
      {canFulfil || update.canCancel ? (
        <div className="records__badges">
          {canFulfil ? (
            <button type="button" className="button button--small" onClick={() => onClose({ how: 'fulfil', id: update.id, version: update.version })}>
              {ht('update.fulfil')}
            </button>
          ) : null}
          {update.canCancel ? (
            <button type="button" className="button button--small" onClick={() => onClose({ how: 'cancel', id: update.id, version: update.version })}>
              {ht('update.cancelRequest')}
            </button>
          ) : null}
        </div>
      ) : null}
    </InfoCallout>
  )
}
