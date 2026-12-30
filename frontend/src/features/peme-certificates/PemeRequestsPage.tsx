import { useCallback, useEffect, useState } from 'react'
import { useSession } from '../../auth/sessionContext.ts'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { appPaths, onAddressChange } from '../../routes/appRoute.ts'
import { localToday } from '../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
import { PAGE_SIZE } from './certificateQuery.ts'
import { certificateRights } from './certificateRights.ts'
import { pt } from './certificateText.ts'
import { ListHead } from './ListHead.tsx'
import { PemeFilterBar } from './PemeFilterBar.tsx'
import { PemeHeader } from './PemeHeader.tsx'
import { applyPemeChoice, applyTile, clearPemeFilters, isPemeNarrowed, pemeFiltersOf, readPemeQuery, writePemeQuery, type PemeQuery } from './pemeQuery.ts'
import { PemeTable } from './PemeTable.tsx'
import { PemeTiles } from './PemeTiles.tsx'
import { apiCertificateServices, type CertificateServices } from './services/index.ts'
import { useExport } from './useExport.ts'
import '../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../workforce-readiness/WorkforceReadinessPage.css'
import './CertificatesPage.css'

/**
 * `/peme-certificates/peme`: where each PEME is waiting (docs/architecture/peme-certificates.md, section 5.2). Only the
 * requests this user may open. The filters, sort and page live in the address; every rule is the server's.
 */
export function PemeRequestsPage({ services = apiCertificateServices }: { services?: CertificateServices }) {
  const { user } = useSession()
  const { canSeeOutcome, export: canExport } = certificateRights(user.permissions)
  const [query, setQuery] = useState<PemeQuery>(() => readPemeQuery(window.location.search, canSeeOutcome))
  const exporting = useExport()
  const clearExport = exporting.clear

  // Replace, not push: filtering isn't a step Back should undo.
  useEffect(() => {
    const search = writePemeQuery(query)
    window.history.replaceState(null, '', `${appPaths.pemeRequests}${search ? `?${search}` : ''}`)
  }, [query])

  // A link to this tab while it is open.
  useEffect(
    () =>
      onAddressChange(() => {
        if (window.location.pathname === appPaths.pemeRequests) {
          setQuery(readPemeQuery(window.location.search, canSeeOutcome))
        }
      }),
    [canSeeOutcome],
  )

  const showList = useCallback(
    (change: (current: PemeQuery) => PemeQuery) => {
      setQuery((current) => ({ ...change(current), page: 1 }))
      clearExport()
    },
    [clearExport],
  )
  const filter = useCallback((patch: Partial<PemeQuery>) => showList((current) => applyPemeChoice(current, patch)), [showList])

  const today = localToday()
  const filters = pemeFiltersOf(query, today, canSeeOutcome)
  const listQuery = { ...filters, sort: query.sort, page: query.page, pageSize: PAGE_SIZE }
  const options = useKept('options', (signal) => services.filterOptions(signal))
  const list = useKept(JSON.stringify(listQuery), (signal) => services.requests(listQuery, signal))

  const shown = list.value
  const pageCount = shown ? Math.max(1, Math.ceil(shown.total / shown.pageSize)) : 1
  // A page past the end (an old link, or fewer PEMEs now): the last one that has rows.
  if (shown && !list.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }

  return (
    <div className="hub workforce peme">
      <PemeHeader active="requests" permissions={user.permissions} />
      <PemeTiles counts={shown?.counts ?? null} busy={list.busy} query={query} onApply={(tile) => showList((current) => applyTile(current, tile))} />
      <section className="hub__main" aria-label={pt('requests.table.caption')}>
        <ListHead
          title={pt('requests.table.title')}
          note={pt('requests.table.onlyYours')}
          onExport={canExport ? () => void exporting.start(() => services.exportRequests(filters, query.sort)) : undefined}
          empty={!shown || shown.total === 0}
          message={exporting.message}
        />
        <PemeFilterBar
          query={query}
          today={today}
          canSeeOutcome={canSeeOutcome}
          options={options.value}
          optionsError={options.error !== null}
          onChange={filter}
          onReset={() => showList(clearPemeFilters)}
        />
        {list.error ? (
          <InfoCallout tone="danger" title={pt('requests.table.loadFailed')}>
            <p>{list.error}</p>
            <button type="button" className="button button--small" onClick={list.retry}>
              {pt('retry')}
            </button>
          </InfoCallout>
        ) : !shown ? (
          <p role="status">{pt('requests.table.loading')}</p>
        ) : (
          <PemeTable
            rows={shown.items}
            total={shown.total}
            page={shown.page}
            pageSize={shown.pageSize}
            busy={list.busy}
            sort={query.sort}
            onSort={(sort) => showList((current) => ({ ...current, sort }))}
            onPage={(page) => setQuery({ ...query, page })}
            completed={query.completed}
            canSeeOutcome={canSeeOutcome}
            empty={
              <div className="hub__empty">
                <p className="hub__strong">{pt(`requests.table.${isPemeNarrowed(query) ? 'emptyFiltered' : 'empty'}.title`)}</p>
                <p>{pt(`requests.table.${isPemeNarrowed(query) ? 'emptyFiltered' : 'empty'}.text`)}</p>
              </div>
            }
          />
        )}
      </section>
    </div>
  )
}
