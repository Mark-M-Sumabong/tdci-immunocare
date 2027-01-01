import { Hospital, Plus } from 'lucide-react'
import { useCallback, useEffect, useState } from 'react'
import { hasPermission, Permission } from '../../auth/permissions.ts'
import { useSession } from '../../auth/sessionContext.ts'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../components/layout/PageHeader.tsx'
import { appPaths, onAddressChange } from '../../routes/appRoute.ts'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
import { ListHead } from '../peme-certificates/ListHead.tsx'
import { useExport } from '../peme-certificates/useExport.ts'
import { AddClinicDialog } from './AddClinicDialog.tsx'
import { ClinicFilterBar } from './ClinicFilterBar.tsx'
import { ClinicPanel } from './ClinicPanel.tsx'
import { applyPreset, clearFilters, filtersOf, hasFilters, PAGE_SIZE, readClinicQuery, writeClinicQuery, type ClinicQuery } from './clinicQuery.ts'
import { ClinicTable } from './ClinicTable.tsx'
import { ct } from './clinicText.ts'
import { ClinicTiles } from './ClinicTiles.tsx'
import { openButtonId } from './openButton.ts'
import { apiClinicServices, type ClinicServices } from './services/index.ts'
import '../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../workforce-readiness/WorkforceReadinessPage.css'
import './ClinicsPage.css'

/**
 * `/clinics`: the clinics the company works with (docs/architecture/clinic-management.md, section 5.1). The filters, sort,
 * page and open panel live in the address. Every rule is the server's; nothing is worked out here.
 */
export function ClinicsPage({ services = apiClinicServices }: { services?: ClinicServices }) {
  const { user } = useSession()
  const canManage = hasPermission(user.permissions, Permission.ClinicsManage)
  const exporting = useExport()
  const [query, setQuery] = useState<ClinicQuery>(() => readClinicQuery(window.location.search))
  const [adding, setAdding] = useState(false)
  const [added, setAdded] = useState<string | null>(null)
  /** Goes up when the clinics changed here, to load everything again. */
  const [round, setRound] = useState(0)

  // Replace, not push: filtering isn't a step Back should undo.
  useEffect(() => {
    const search = writeClinicQuery(query)
    window.history.replaceState(null, '', `${appPaths.clinics}${search ? `?${search}` : ''}`)
  }, [query])

  // A link to this page while it is open, e.g. its own menu item.
  useEffect(
    () =>
      onAddressChange(() => {
        if (window.location.pathname.startsWith(appPaths.clinics)) {
          setQuery(readClinicQuery(window.location.search))
        }
      }),
    [],
  )

  // Another list: the clinic that was open may not be on it.
  const clearMessage = exporting.clear
  const showList = useCallback(
    (change: (current: ClinicQuery) => ClinicQuery) => {
      setQuery((current) => ({ ...change(current), page: 1, clinicId: null }))
      setAdded(null)
      clearMessage()
    },
    [clearMessage],
  )
  const filter = useCallback((patch: Partial<ClinicQuery>) => showList((current) => ({ ...current, ...patch })), [showList])

  const summary = useKept(`summary ${round}`, (signal) => services.summary(signal))
  const options = useKept(`options ${round}`, (signal) => services.filterOptions(signal))
  const filters = filtersOf(query)
  const listQuery = { ...filters, sort: query.sort, page: query.page, pageSize: PAGE_SIZE }
  const list = useKept(`${JSON.stringify(listQuery)} ${round}`, (signal) => services.list(listQuery, signal))

  const shown = list.value
  const pageCount = shown ? Math.max(1, Math.ceil(shown.total / shown.pageSize)) : 1
  // A page past the end (an old link, or fewer clinics now): the last one that has rows.
  if (shown && !list.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }
  const empty = hasFilters(query) ? 'table.emptyFiltered' : 'table.empty'

  const closePanel = () => {
    const id = query.clinicId
    setQuery({ ...query, clinicId: null })
    // The panel returns the focus to the row that first opened it; the last one opened is where the user is.
    window.setTimeout(() => (id === null ? undefined : document.getElementById(openButtonId(id))?.focus()))
  }

  return (
    <div className="hub workforce clinics">
      <PageHeader
        title={ct('title')}
        icon={<Hospital size={24} aria-hidden="true" />}
        actions={
          canManage ? (
            <button type="button" className="button button--primary" disabled={!options.value} onClick={() => setAdding(true)}>
              <Plus size={16} aria-hidden="true" />
              {ct('add.button')}
            </button>
          ) : undefined
        }
      />
      <p className="hub__subtitle">{ct('subtitle')}</p>
      <div role="status">
        {added ? (
          <InfoCallout tone="success" className="clinics__added">
            <p>{ct('add.done', { name: added })}</p>
          </InfoCallout>
        ) : null}
      </div>

      <ClinicTiles summary={summary} query={query} onApply={(preset) => showList((current) => applyPreset(current, preset))} />
      <p className="hub__muted workforce__as-of">{ct('tiles.asOf')}</p>

      <div className={`hub__layout${query.clinicId ? ' hub__layout--open' : ''}`}>
        <section className="hub__main" aria-label={ct('table.caption')}>
          <ListHead
            title={ct('table.title')}
            note={null}
            onExport={() => void exporting.start(() => services.exportList(filters, query.sort))}
            empty={!shown || shown.total === 0}
            message={exporting.message}
          />
          <ClinicFilterBar query={query} options={options.value} optionsError={options.error !== null} onChange={filter} onReset={() => showList(clearFilters)} />
          {list.error ? (
            <InfoCallout tone="danger" title={ct('table.loadFailed')}>
              <p>{list.error}</p>
              <button type="button" className="button button--small" onClick={list.retry}>
                {ct('retry')}
              </button>
            </InfoCallout>
          ) : !shown ? (
            <p role="status">{ct('table.loading')}</p>
          ) : (
            <ClinicTable
              list={shown}
              busy={list.busy}
              sort={query.sort}
              onSort={(sort) => filter({ sort })}
              onPage={(page) => setQuery({ ...query, page, clinicId: null })}
              openId={query.clinicId}
              onOpen={(clinic) => setQuery({ ...query, clinicId: clinic.id })}
              empty={
                <div className="hub__empty">
                  <p className="hub__strong">{ct(`${empty}.title`)}</p>
                  <p>{ct(`${empty}.text`)}</p>
                </div>
              }
            />
          )}
        </section>
        {query.clinicId ? (
          <ClinicPanel
            key={query.clinicId}
            clinicId={query.clinicId}
            row={shown?.items.find((clinic) => clinic.id === query.clinicId) ?? null}
            service={services}
            onClose={closePanel}
          />
        ) : null}
      </div>
      {adding && options.value ? (
        <AddClinicDialog
          serviceTypes={options.value.addableServices}
          service={services}
          onClose={() => setAdding(false)}
          onUnsure={() => setRound((current) => current + 1)}
          onAdded={(clinicId, name) => {
            setAdding(false)
            showList(clearFilters)
            setAdded(name)
            setQuery((current) => ({ ...current, clinicId }))
            setRound((current) => current + 1)
          }}
        />
      ) : null}
    </div>
  )
}
