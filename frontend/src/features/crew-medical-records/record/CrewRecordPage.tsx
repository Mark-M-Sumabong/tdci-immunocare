import { FileHeart, ListChecks, Upload } from 'lucide-react'
import { lazy, Suspense, useEffect, useMemo, useState } from 'react'
import { useSession } from '../../../auth/sessionContext.ts'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../../components/layout/PageHeader.tsx'
import { FilterTabs } from '../../../components/navigation/FilterTabs.tsx'
import { appPaths, navigate, onAddressChange } from '../../../routes/appRoute.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import { localToday } from '../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { NextReviewDialog } from '../actions/recordUpdate/NextReviewDialog.tsx'
import { CloseUpdateDialog, type CloseUpdate } from '../hub/CloseUpdateDialog.tsx'
import { RecordActions } from '../hub/RecordActions.tsx'
import { RecordNotices } from '../hub/RecordNotices.tsx'
import { RecordSection } from '../hub/RecordPreviewSections.tsx'
import { recordRights } from '../hub/recordRights.ts'
import { ht, rt } from '../hub/recordsText.ts'
import { RequestRecordUpdateDialog } from '../hub/RequestRecordUpdateDialog.tsx'
import { useRecordFileViewer } from '../hub/useRecordFileViewer.tsx'
import { apiCrewRecordServices, type CrewRecordServices } from '../services/index.ts'
import { PREVIEW_TABS, type CrewRecordRow, type RecordPreview, type RecordPreviewTab } from '../types.ts'
import { CrewRecordSummary } from './CrewRecordSummary.tsx'
import { readRecordTab, writeRecordTab } from './recordTab.ts'
import '../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../hub/CrewMedicalRecordsPage.css'
import './CrewRecordPage.css'

// Loaded with its first use, as on the hub.
const UploadCertificateDialog = lazy(() =>
  import('../actions/uploadCertificate/UploadCertificateDialog.tsx').then((module) => ({ default: module.UploadCertificateDialog })),
)

type OpenDialog =
  | { kind: 'request'; crew: CrewRecordRow }
  | { kind: 'review'; crew: CrewRecordRow; review: RecordPreview['nextReview'] }
  | { kind: 'close'; close: CloseUpdate }
  | { kind: 'upload' }
  | null

type CrewRecordPageProps = {
  crewId: number
  /** Starts a medical request that renews the crew member's record. */
  onRequestRenewal: (crewId: number) => void
  services?: Pick<CrewRecordServices, 'preview' | 'updates' | 'reviews'>
}

/**
 * `/crew-medical-records/{crewId}`: one crew member's full record (crew-medical-records.md, section 21). It asks for one
 * section at a time, so the access log says what was read. Clinical sections follow the server's answer.
 * Mount it with the crew member as its key: one person's record never stands under another's name.
 */
export function CrewRecordPage({ crewId, onRequestRenewal, services = apiCrewRecordServices }: CrewRecordPageProps) {
  const { user } = useSession()
  const rights = useMemo(() => recordRights(user.permissions), [user.permissions])
  const [tab, setTab] = useState<RecordPreviewTab>(() => readRecordTab(window.location.search))
  const [crew, setCrew] = useState<CrewRecordRow | null>(null)
  const [dialog, setDialog] = useState<OpenDialog>(null)
  const [message, setMessage] = useState<string | null>(null)
  // Goes up when the record changed here, to load it again.
  const [version, setVersion] = useState(0)
  const { value, busy, error, retry } = useKept(`${tab}-${version}`, (signal) => services.preview.get(crewId, tab, signal))
  const files = useRecordFileViewer(crewId, services.preview)

  // The name stays on screen when another section can't be loaded.
  if (value && value.crew !== crew) {
    setCrew(value.crew)
  }

  useEffect(() => onAddressChange(() => setTab(readRecordTab(window.location.search))), [])

  const show = (next: RecordPreviewTab) => {
    setTab(next)
    // Replace, not push: Back leaves the record.
    window.history.replaceState(null, '', `${appPaths.crewRecord(crewId)}${writeRecordTab(next)}`)
  }
  const changed = (text: string) => {
    setDialog(null)
    setMessage(text)
    setVersion((current) => current + 1)
  }
  const requests = crew ? appPaths.crewRequestsOf(crew.employeeNumber) : null

  return (
    <div className="hub records crew-record">
      <div>
        <PageHeader
          title={rt('fullRecord')}
          icon={<FileHeart size={24} aria-hidden="true" />}
          breadcrumbs={[
            { id: 'records', label: ht('title'), href: appPaths.crewRecords },
            { id: 'record', label: crew?.name ?? rt('fullRecord') },
          ]}
          breadcrumbLabel={rt('record.breadcrumb')}
          onNavigate={navigate}
        />
        {crew ? (
          <>
            <CrewRecordSummary crew={crew} />
            <div className="crew-record__actions print-hidden" role="group" aria-label={rt('record.actions')}>
              <RecordActions crewId={crewId} crew={crew} rights={rights} onRequestUpdate={(row) => setDialog({ kind: 'request', crew: row })} onRequestRenewal={onRequestRenewal} />
              {rights.upload ? (
                <button type="button" className="button" onClick={() => setDialog({ kind: 'upload' })}>
                  <Upload size={16} aria-hidden="true" />
                  {rt('record.upload')}
                </button>
              ) : null}
              {requests ? (
                <a className="button" href={requests} onClick={(event) => followLink(event, requests)}>
                  <ListChecks size={16} aria-hidden="true" />
                  {rt('record.requests')}
                </a>
              ) : null}
            </div>
            <div className="crew-record__notices">
              <RecordNotices
                crew={crew}
                value={value}
                rights={rights}
                onCloseUpdate={(close) => setDialog({ kind: 'close', close })}
                onSetReview={(row, review) => setDialog({ kind: 'review', crew: row, review })}
              />
            </div>
          </>
        ) : null}
        <div role="status">{message ? <p className="hub__note">{message}</p> : null}</div>
        {crew ? <FilterTabs label={ht('preview.tabsLabel')} activeId={tab} tabs={PREVIEW_TABS.map((id) => ({ id, label: ht(`preview.tabs.${id}`) }))} onChange={show} /> : null}
        {error ? (
          <InfoCallout tone="danger" title={rt('record.failed')}>
            <p>{error}</p>
            <div className="records__badges">
              <button type="button" className="button button--small" onClick={retry}>
                {rt('retry')}
              </button>
              <a className="button button--small" href={appPaths.crewRecords} onClick={(event) => followLink(event, appPaths.crewRecords)}>
                {rt('record.back')}
              </a>
            </div>
          </InfoCallout>
        ) : busy || !value ? (
          <p role="status">{rt('record.loading')}</p>
        ) : (
          <section className="crew-record__section" aria-label={ht(`preview.tabs.${tab}`)}>
            <RecordSection preview={value} requestLinks={rights.viewRequests} onView={files.view} />
          </section>
        )}
        {files.error ? (
          <p className="hub__problem" role="alert">
            {files.error}
          </p>
        ) : null}
      </div>
      {files.dialog}
      {dialog?.kind === 'request' ? (
        <RequestRecordUpdateDialog crew={dialog.crew} today={localToday()} service={services.updates} onClose={() => setDialog(null)} onSent={() => changed(ht('update.sent'))} />
      ) : null}
      {dialog?.kind === 'review' ? (
        <NextReviewDialog crew={dialog.crew} review={dialog.review} service={services.reviews} onClose={() => setDialog(null)} onSaved={(_review, text) => changed(text)} />
      ) : null}
      {dialog?.kind === 'close' ? (
        <CloseUpdateDialog
          close={dialog.close}
          service={services.updates}
          onClose={() => setDialog(null)}
          onDone={() => changed(ht(dialog.close.how === 'cancel' ? 'update.cancelled' : 'update.fulfilled'))}
        />
      ) : null}
      {dialog?.kind === 'upload' ? (
        <Suspense fallback={null}>
          <UploadCertificateDialog
            crewId={crewId}
            canEdit={rights.edit}
            onSaved={() => setVersion((current) => current + 1)}
            onClose={(note) => {
              setDialog(null)
              if (note) setMessage(note)
            }}
            onView={(saved) => {
              setDialog(null)
              // The form lets the user pick somebody else.
              if (saved.crewId === crewId) show('certificates')
              else navigate(appPaths.crewRecord(saved.crewId))
            }}
          />
        </Suspense>
      ) : null}
    </div>
  )
}
