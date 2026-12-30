import { BadgeCheck, Download } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { useSession } from '../../auth/sessionContext.ts'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../components/layout/PageHeader.tsx'
import { appPaths, onAddressChange } from '../../routes/appRoute.ts'
import { saveBlob } from '../../utils/saveBlob.ts'
import { describeProblem } from '../medical-requests/services/http.ts'
import { localToday } from '../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
import { CertificateTypesCard, ExpiryMonthsCard } from './CertificateCharts.tsx'
import { CertificateFilterBar } from './CertificateFilterBar.tsx'
import { CertificatePanel } from './CertificatePanel.tsx'
import {
  applyChoice,
  applyMonth,
  applyPreset,
  clearFilters,
  DEFAULT_PRESET,
  filtersOf,
  isMonthShown,
  isNarrowed,
  PAGE_SIZE,
  readCertificateQuery,
  writeCertificateQuery,
  type CertificateQuery,
} from './certificateQuery.ts'
import { certificateRights } from './certificateRights.ts'
import { keyedRows, openRowId } from './certificateRows.ts'
import { CertificateTable } from './CertificateTable.tsx'
import { pt } from './certificateText.ts'
import { CertificateTiles } from './CertificateTiles.tsx'
import { apiCertificateServices, type CertificateServices } from './services/index.ts'
import '../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../workforce-readiness/WorkforceReadinessPage.css'
import './CertificatesPage.css'

type CertificatesPageProps = {
  /** Opens the request wizard for a crew member's certificate (P-3). */
  onRequest: (crewId: number, certificateType: string) => void
  services?: CertificateServices
}

/**
 * `/peme-certificates`: which certificates to renew next (docs/architecture/peme-certificates.md, section 5.1). The
 * filters, sort, page and open panel live in the address. Every rule is the server's; nothing is worked out here.
 */
export function CertificatesPage({ onRequest, services = apiCertificateServices }: CertificatesPageProps) {
  const { user } = useSession()
  const rights = useMemo(() => certificateRights(user.permissions), [user.permissions])
  /** What the last export did. */
  const [message, setMessage] = useState<{ kind: 'working' | 'done' | 'failed'; text: string } | null>(null)
  const [query, setQuery] = useState<CertificateQuery>(() => readCertificateQuery(window.location.search))
  /** The row clicked: a crew member can have several. */
  const [clickedKey, setClickedKey] = useState<string | null>(null)

  // Replace, not push: filtering isn't a step Back should undo.
  useEffect(() => {
    const search = writeCertificateQuery(query)
    window.history.replaceState(null, '', `${appPaths.peme}${search ? `?${search}` : ''}`)
  }, [query])

  // A link to this page while it is open, e.g. its own menu item.
  useEffect(
    () =>
      onAddressChange(() => {
        if (window.location.pathname.startsWith(appPaths.peme)) {
          setQuery(readCertificateQuery(window.location.search))
        }
      }),
    [],
  )

  // Another list: whoever was open may not be on it.
  const showList = useCallback((change: (current: CertificateQuery) => CertificateQuery) => {
    setQuery((current) => ({ ...change(current), page: 1, crewId: null }))
    setMessage(null)
  }, [])
  const filter = useCallback((patch: Partial<CertificateQuery>) => showList((current) => applyChoice(current, patch)), [showList])

  const summary = useKept('summary', (signal) => services.summary(signal))
  const options = useKept('options', (signal) => services.filterOptions(signal))
  // The company's today once known: it can differ from this computer's.
  const today = summary.value?.today ?? localToday()
  const filters = filtersOf(query, today)
  const listQuery = { ...filters, sort: query.sort, page: query.page, pageSize: PAGE_SIZE }
  const list = useKept(JSON.stringify(listQuery), (signal) => services.list(listQuery, signal))

  const shown = list.value
  const rows = useMemo(() => keyedRows(shown?.items ?? []), [shown])
  const pageCount = shown ? Math.max(1, Math.ceil(shown.total / shown.pageSize)) : 1
  // A page past the end (an old link, or fewer certificates now): the last one that has rows.
  if (shown && !list.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }
  const ofCrew = rows.filter((row) => row.crew.crewId === query.crewId)
  const openRow = ofCrew.find((row) => row.key === clickedKey) ?? ofCrew[0] ?? null

  const closePanel = () => {
    setQuery({ ...query, crewId: null })
    // The panel returns the focus to the row that first opened it; the last one opened is where the user is.
    window.setTimeout(() => (openRow ? document.getElementById(openRowId(openRow.key))?.focus() : undefined))
  }
  const exportList = async () => {
    setMessage({ kind: 'working', text: pt('export.working') })
    try {
      const { blob, fileName } = await services.exportList(filters, query.sort)
      saveBlob(blob, fileName)
      setMessage({ kind: 'done', text: pt('export.done', { name: fileName }) })
    } catch (error) {
      setMessage({ kind: 'failed', text: pt('export.failed', { message: describeProblem(error) }) })
    }
  }

  return (
    <div className="hub workforce peme">
      <PageHeader title={pt('title')} icon={<BadgeCheck size={24} aria-hidden="true" />} />
      <p className="hub__subtitle">{pt('subtitle')}</p>

      <CertificateTiles summary={summary} query={query} onApply={(preset) => showList((current) => applyPreset(current, preset))} />
      {summary.value ? (
        <div className="workforce__cards">
          <ExpiryMonthsCard
            months={summary.value.months}
            isShown={(month) => isMonthShown(query, month)}
            // Choosing the month shown now takes the filter away again.
            onChoose={(month) => showList((current) => (isMonthShown(current, month) ? clearFilters(current) : applyMonth(current, month)))}
          />
          <CertificateTypesCard types={summary.value.types} />
        </div>
      ) : null}

      <div className={`hub__layout${query.crewId ? ' hub__layout--open' : ''}`}>
        <section className="hub__main" aria-label={pt('table.caption')}>
          <div className="workforce__list-head">
            <h2 className="hub__group-title">{pt('table.title')}</h2>
            {rights.export ? (
              <button type="button" className="button button--small" disabled={!shown || shown.total === 0 || message?.kind === 'working'} onClick={() => void exportList()}>
                <Download size={15} aria-hidden="true" />
                {pt('export.button')}
              </button>
            ) : null}
          </div>
          {rights.viewRecord ? null : <p className="hub__muted peme__only-required">{pt('table.onlyRequired')}</p>}
          <div role="status">{message ? <p className={message.kind === 'failed' ? 'hub__problem' : 'hub__note'}>{message.text}</p> : null}</div>
          <CertificateFilterBar
            query={query}
            today={today}
            options={options.value}
            optionsError={options.error !== null}
            onChange={filter}
            onReset={() => showList(clearFilters)}
          />
          {list.error ? (
            <InfoCallout tone="danger" title={pt('table.loadFailed')}>
              <p>{list.error}</p>
              <button type="button" className="button button--small" onClick={list.retry}>
                {pt('retry')}
              </button>
            </InfoCallout>
          ) : !shown ? (
            <p role="status">{pt('table.loading')}</p>
          ) : (
            <CertificateTable
              rows={rows}
              total={shown.total}
              page={shown.page}
              pageSize={shown.pageSize}
              busy={list.busy}
              sort={query.sort}
              onSort={(sort) => showList((current) => ({ ...current, sort }))}
              onPage={(page) => setQuery({ ...query, page, crewId: null })}
              openKey={openRow?.key ?? null}
              onOpen={(row) => {
                setClickedKey(row.key)
                setQuery({ ...query, crewId: row.crew.crewId })
              }}
              empty={<EmptyList query={query} onShowAll={() => filter({ preset: 'all' })} />}
            />
          )}
        </section>
        {query.crewId ? (
          <CertificatePanel
            key={query.crewId}
            crewId={query.crewId}
            crew={openRow?.crew ?? null}
            rights={rights}
            service={services}
            onClose={closePanel}
            onRequest={onRequest}
          />
        ) : null}
      </div>
    </div>
  )
}

/** With a tile on, the way out is one click: the search looks in the tile's certificates only. */
export function EmptyList({ query, onShowAll }: { query: CertificateQuery; onShowAll: () => void }) {
  const narrowed = isNarrowed(query)
  const text = narrowed ? 'emptyFiltered' : query.preset === DEFAULT_PRESET ? 'emptyRenew' : query.preset === 'all' ? 'empty' : 'emptyFiltered'
  return (
    <div className="hub__empty">
      <p className="hub__strong">{pt(`table.${text}.title`)}</p>
      <p>{pt(`table.${text}.text`)}</p>
      {query.preset === 'all' ? null : (
        <button type="button" className="button button--small" onClick={onShowAll}>
          {pt(narrowed ? 'table.showAllMatching' : 'table.showAll')}
        </button>
      )}
    </div>
  )
}
