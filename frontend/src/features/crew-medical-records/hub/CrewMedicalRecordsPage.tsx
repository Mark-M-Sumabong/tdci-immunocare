import { FolderHeart } from 'lucide-react'
import { lazy, Suspense, useCallback, useEffect, useMemo, useState } from 'react'
import { useSession } from '../../../auth/sessionContext.ts'
import { changeRows, type RowSelection } from '../../../components/data/rowSelection.ts'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../../components/layout/PageHeader.tsx'
import { appPaths, navigate, onAddressChange } from '../../../routes/appRoute.ts'
import { saveBlob } from '../../../utils/saveBlob.ts'
import { describeProblem } from '../../medical-requests/services/http.ts'
import { localToday } from '../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { NextReviewDialog } from '../actions/recordUpdate/NextReviewDialog.tsx'
import { apiCrewRecordServices, type CrewRecordServices } from '../services/index.ts'
import type { ExportedFile } from '../services/recordsExport.ts'
import { MAX_SELECTED, type CrewRecordRow, type MedicalSummary, type RecordPreview } from '../types.ts'
import { CertificateStatusBarsCard } from './CertificateStatusBarsCard.tsx'
import { CloseUpdateDialog, type CloseUpdate } from './CloseUpdateDialog.tsx'
import { ComplianceDonutCard } from './ComplianceDonutCard.tsx'
import { MedicalSummaryPrint } from './MedicalSummaryPrint.tsx'
import { openButtonId } from './openButton.ts'
import { QuickAccessBar } from './QuickAccessBar.tsx'
import { RecordPreviewPanel } from './RecordPreviewPanel.tsx'
import { recordRights } from './recordRights.ts'
import { RecordsDashboardTiles } from './RecordsDashboardTiles.tsx'
import { RecordsFilters } from './RecordsFilters.tsx'
import { RecordsInsightsCard } from './RecordsInsightsCard.tsx'
import { applyFigure, clearFilters, filtersOf, hasFilters, PAGE_SIZE, readRecordsQuery, trendDates, writeRecordsQuery, type RecordsQuery } from './recordsQuery.ts'
import { RecordsTable } from './RecordsTable.tsx'
import { ht, rt } from './recordsText.ts'
import { RequestRecordUpdateDialog } from './RequestRecordUpdateDialog.tsx'
import { TrendRangePicker } from './TrendRangePicker.tsx'
import '../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import './CrewMedicalRecordsPage.css'

// Loaded with its first use: the hub opens without the certificate form.
const UploadCertificateDialog = lazy(() =>
  import('../actions/uploadCertificate/UploadCertificateDialog.tsx').then((module) => ({ default: module.UploadCertificateDialog })),
)

type Selection = RowSelection<number, CrewRecordRow>
/** What the last export, report, summary or update request did. */
type Message = { kind: 'working' | 'done' | 'failed'; text: string } | null
type OpenDialog =
  | { kind: 'request'; crew: CrewRecordRow }
  | { kind: 'review'; crew: CrewRecordRow; review: RecordPreview['nextReview'] }
  | { kind: 'upload'; crewId: number | null } | { kind: 'close'; close: CloseUpdate } | null

const NOTHING_SELECTED: Selection = new Map()

type CrewMedicalRecordsPageProps = {
  /** Medical History Review: a page of its own later. */
  onOpenHistory: () => void
  /** Starts a medical request that renews the crew member's record. */
  onRequestRenewal: (crewId: number) => void
  /** Opens Upload Certificate with the page: `/crew-medical-records/new?mode=certificates`. */
  startUpload?: { crewId: number | null } | null
  services?: CrewRecordServices
}

/**
 * `/crew-medical-records`: the records hub (docs/architecture/crew-medical-records.md, Module B2). The filters, sort,
 * page, trend period and open preview live in the address. What each user sees is decided by the server's answers.
 */
export function CrewMedicalRecordsPage({ onOpenHistory, onRequestRenewal, startUpload = null, services = apiCrewRecordServices }: CrewMedicalRecordsPageProps) {
  const { user } = useSession()
  const rights = useMemo(() => recordRights(user.permissions), [user.permissions])
  const today = localToday()
  const [query, setQuery] = useState<RecordsQuery>(() => readRecordsQuery(window.location.search, today))
  const [selection, setSelection] = useState<Selection>(NOTHING_SELECTED)
  const [selectionFull, setSelectionFull] = useState(false)
  const [dialog, setDialog] = useState<OpenDialog>(() => (startUpload && rights.upload ? { kind: 'upload', crewId: startUpload.crewId } : null))
  const [message, setMessage] = useState<Message>(null)
  const [printed, setPrinted] = useState<MedicalSummary | null>(null)
  // Goes up when a record changed here: everything shown is loaded again.
  const [version, setVersion] = useState(0)

  // Replace, not push: filtering isn't a step Back should undo.
  useEffect(() => {
    const search = writeRecordsQuery(query)
    window.history.replaceState(null, '', `${appPaths.crewRecords}${search ? `?${search}` : ''}`)
  }, [query])

  // A link to this page while it is open, e.g. a notice in the bell.
  useEffect(
    () =>
      onAddressChange(() => {
        if (window.location.pathname.startsWith(appPaths.crewRecords)) {
          setQuery(readRecordsQuery(window.location.search, localToday()))
        }
      }),
    [],
  )

  // Another list: rows chosen on the last one no longer apply.
  const showList = useCallback((change: (current: RecordsQuery) => RecordsQuery) => {
    setQuery((current) => ({ ...change(current), page: 1, crewId: null }))
    setSelection(NOTHING_SELECTED)
    setSelectionFull(false)
    setMessage(null)
  }, [])
  const filter = useCallback((patch: Partial<RecordsQuery>) => showList((current) => ({ ...current, ...patch })), [showList])

  const dates = trendDates(query, today)
  const filters = filtersOf(query)
  const listQuery = { ...filters, sort: query.sort, page: query.page, pageSize: PAGE_SIZE }
  const options = useKept('options', (signal) => services.records.filterOptions(signal))
  const dashboard = useKept(JSON.stringify([dates, version]), (signal) => services.dashboard.get(dates, signal))
  const list = useKept(JSON.stringify([listQuery, version]), (signal) => services.records.list(listQuery, signal))

  const shown = list.value
  const pageCount = shown ? Math.max(1, Math.ceil(shown.total / shown.pageSize)) : 1
  // A page past the end (an old link, or fewer crew now): the last one that has rows.
  if (shown && !list.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }

  const row = shown?.items.find((crew) => crew.crewId === query.crewId) ?? null
  const onlySelected = selection.size === 1 ? [...selection.values()][0] : null
  // A row selected earlier can have changed since; the one on screen is newer.
  const target = query.crewId ? row : onlySelected ? (shown?.items.find((crew) => crew.crewId === onlySelected.crewId) ?? onlySelected) : null

  const closePreview = () => {
    const id = query.crewId
    setQuery({ ...query, crewId: null })
    // The panel returns the focus to the row that first opened it; the last one previewed is where the user is.
    window.setTimeout(() => (id === null ? undefined : document.getElementById(openButtonId(id))?.focus()))
  }

  const run = async (work: () => Promise<string | null>) => {
    setMessage({ kind: 'working', text: ht('actions.working') })
    try {
      const done = await work()
      setMessage(done === null ? null : { kind: 'done', text: done })
    } catch (error) {
      setMessage({ kind: 'failed', text: ht('actions.failed', { message: describeProblem(error) }) })
    }
  }
  const save = (file: Promise<ExportedFile>) =>
    run(async () => {
      const { blob, fileName } = await file
      saveBlob(blob, fileName)
      return ht('actions.done', { name: fileName })
    })
  const summarize = (crew: CrewRecordRow) =>
    void run(async () => {
      setPrinted(await services.preview.summary(crew.crewId))
      return null
    })

  // Prints once the summary is on the page, then takes it away, so the browser's own Print shows the page again.
  useEffect(() => {
    if (!printed) return undefined
    const done = () => setPrinted(null)
    window.addEventListener('afterprint', done)
    window.print()
    return () => window.removeEventListener('afterprint', done)
  }, [printed])

  const recordChanged = (text: string) => {
    setDialog(null)
    setMessage({ kind: 'done', text })
    setVersion((current) => current + 1)
  }
  // With clinical access the update is prepared; without it a colleague is asked (C-10).
  const requestUpdate = (crew: CrewRecordRow) =>
    rights.startUpdate ? navigate(appPaths.crewRecordUpdateNew({ crewId: crew.crewId })) : setDialog({ kind: 'request', crew })
  const empty = ht(hasFilters(query) ? 'table.emptyFiltered.title' : 'table.empty.title')
  const emptyText = ht(hasFilters(query) ? 'table.emptyFiltered.text' : 'table.empty.text')

  return (
    <div className="hub records">
      <div className={printed ? 'print-hidden' : undefined}>
        <PageHeader
          title={ht('title')}
          icon={<FolderHeart size={24} aria-hidden="true" />}
          actions={
            <TrendRangePicker
              query={query}
              today={today}
              shown={dashboard.value}
              onChange={(range) => setQuery((current) => ({ ...current, ...range }))}
            />
          }
        />
        <p className="hub__subtitle">{ht('subtitle')}</p>

        <RecordsDashboardTiles dashboard={dashboard} query={query} onApply={(preset) => showList((current) => applyFigure(current, { preset }))} />
        {dashboard.value ? (
          <div className="records__cards">
            <ComplianceDonutCard dashboard={dashboard.value} />
            <CertificateStatusBarsCard certificates={dashboard.value.certificates} />
            <RecordsInsightsCard dashboard={dashboard.value} onShow={(figure) => showList((current) => applyFigure(current, figure))} />
          </div>
        ) : null}

        <QuickAccessBar
          rights={rights}
          crew={target}
          selected={selection.size}
          total={shown?.total ?? null}
          busy={message?.kind === 'working'}
          onUpload={(crewId) => setDialog({ kind: 'upload', crewId })}
          onRequestUpdate={requestUpdate}
          onSummary={summarize}
          onExport={() => void save(selection.size > 0 ? services.exports.selected([...selection.keys()], query.sort) : services.exports.filtered(filters, query.sort))}
          onReport={() => void save(services.exports.complianceReport(dates))}
          onHistory={onOpenHistory}
        />
        <div role="status">{message ? <p className={message.kind === 'failed' ? 'hub__problem' : 'hub__note'}>{message.text}</p> : null}</div>

        <div className={`hub__layout${query.crewId ? ' hub__layout--open' : ''}`}>
          <section className="hub__main" aria-label={ht('table.caption')}>
            <h2 className="hub__group-title">{ht('table.title')}</h2>
            <RecordsFilters query={query} options={options.value} optionsError={options.error !== null} onChange={filter} onReset={() => showList(clearFilters)} />
            {selection.size > 0 ? (
              <div className="hub__selection print-hidden" role="status">
                <span>{ht('selection.count', { count: selection.size })}</span>
                <button
                  type="button"
                  className="button button--small"
                  onClick={() => {
                    setSelection(NOTHING_SELECTED)
                    setSelectionFull(false)
                  }}
                >
                  {ht('selection.clear')}
                </button>
                {selectionFull ? <span className="hub__problem">{ht('selection.full', { count: MAX_SELECTED })}</span> : null}
              </div>
            ) : null}
            {list.error ? (
              <InfoCallout tone="danger" title={ht('table.loadFailed')}>
                <p>{list.error}</p>
                <button type="button" className="button button--small" onClick={list.retry}>
                  {rt('retry')}
                </button>
              </InfoCallout>
            ) : !shown ? (
              <p role="status">{ht('table.loading')}</p>
            ) : (
              <RecordsTable
                list={shown}
                busy={list.busy}
                sort={query.sort}
                onSort={(sort) => setQuery({ ...query, sort, page: 1 })}
                onPage={(page) => setQuery({ ...query, page })}
                selection={{
                  isSelected: (crew) => selection.has(crew.crewId),
                  onChange: (rows, selected) => {
                    const next = changeRows(selection, rows, selected, MAX_SELECTED, (crew) => crew.crewId)
                    setSelection(next.selection)
                    setSelectionFull(next.full)
                  },
                }}
                openId={query.crewId}
                onOpen={(crew) => setQuery({ ...query, crewId: crew.crewId })}
                empty={
                  <div className="hub__empty">
                    <p className="hub__strong">{empty}</p>
                    <p>{emptyText}</p>
                  </div>
                }
              />
            )}
          </section>
          {query.crewId ? (
            <RecordPreviewPanel
              crewId={query.crewId}
              row={row}
              rights={rights}
              service={services.preview}
              version={version}
              onClose={closePreview}
              onRequestUpdate={requestUpdate}
              onRequestRenewal={onRequestRenewal}
              onCloseUpdate={(close) => setDialog({ kind: 'close', close })}
              onSummary={summarize}
              onSetReview={(crew, review) => setDialog({ kind: 'review', crew, review })}
            />
          ) : null}
        </div>
      </div>
      {dialog?.kind === 'request' ? (
        <RequestRecordUpdateDialog
          crew={dialog.crew}
          today={today}
          service={services.updates}
          onClose={() => setDialog(null)}
          onSent={() => recordChanged(ht('update.sent'))}
        />
      ) : null}
      {dialog?.kind === 'upload' ? (
        <Suspense fallback={null}>
          <UploadCertificateDialog
            crewId={dialog.crewId}
            canEdit={rights.edit}
            onSaved={() => setVersion((current) => current + 1)}
            onClose={(note) => {
              setDialog(null)
              if (note) setMessage({ kind: 'done', text: note })
            }}
            onView={(crew) => {
              setDialog(null)
              navigate(appPaths.crewRecordInList(crew.crewId, crew.employeeNumber))
            }}
          />
        </Suspense>
      ) : null}
      {dialog?.kind === 'review' ? (
        <NextReviewDialog
          crew={dialog.crew}
          review={dialog.review}
          service={services.reviews}
          onClose={() => setDialog(null)}
          onSaved={(_review, text) => recordChanged(text)}
        />
      ) : null}
      {dialog?.kind === 'close' ? (
        <CloseUpdateDialog
          close={dialog.close}
          service={services.updates}
          onClose={() => setDialog(null)}
          onDone={() => recordChanged(ht(dialog.close.how === 'cancel' ? 'update.cancelled' : 'update.fulfilled'))}
        />
      ) : null}
      {printed ? <MedicalSummaryPrint summary={printed} /> : null}
    </div>
  )
}
