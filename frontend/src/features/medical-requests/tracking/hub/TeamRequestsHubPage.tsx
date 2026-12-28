import { ArrowLeft, ClipboardList, Printer, Search } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { hasPermission, Permission } from '../../../../auth/permissions.ts'
import { useSession } from '../../../../auth/sessionContext.ts'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../../../components/layout/PageHeader.tsx'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import { rememberListAddress } from '../../../../routes/listReturn.ts'
import { saveBlob } from '../../../../utils/saveBlob.ts'
import { describeProblem } from '../../services/http.ts'
import { apiTrackingServices, type TrackingServices } from '../services/index.ts'
import { MAX_SELECTED, type TrackingGroup, type TrackingItem } from '../types.ts'
import { DashboardTiles } from './DashboardTiles.tsx'
import { ExportButton, ExportMessage, ExportPanel, type ExportChoice, type ExportState } from './ExportButton.tsx'
import { GroupedView } from './GroupedView.tsx'
import {
  applyTile,
  datesOf,
  filtersOf,
  groupOf,
  hasHubFilters,
  HUB_PAGE_SIZE,
  localToday,
  readHubQuery,
  resetFilters,
  scopeOf,
  switchTab,
  visibleTabs,
  writeHubQuery,
  type HubQuery,
  type HubTab,
} from './hubQuery.ts'
import { ht, hubStatusLabel, printedDates } from './hubText.ts'
import { PrintList, type PrintedList } from './PrintList.tsx'
import { loadPrintRows } from './printRows.ts'
import { RequestFilters } from './RequestFilters.tsx'
import { RequestPreviewPanel } from './RequestPreviewPanel.tsx'
import { RequestsTable } from './RequestsTable.tsx'
import { ScopeTabs } from './ScopeTabs.tsx'
import { changeSelection, type Selection } from './selection.ts'
import { openButtonId } from './tableTexts.ts'
import { useKept } from './useKept.ts'
import './TeamRequestsHubPage.css'

const NOTHING_SELECTED: Selection = new Map()

/**
 * `/medical-requests/team`: the Team Requests hub (docs/architecture/medical-request-tracking.md, Module B2). Tiles,
 * tabs by scope, filters, the table with its preview, export and print. The tab, filters, sort and page live in the
 * address. Everything shown is limited to the user's scope by the server; the tabs only follow the same permissions.
 */
export function TeamRequestsHubPage({ services = apiTrackingServices }: { services?: TrackingServices }) {
  const { user } = useSession()
  const canExport = hasPermission(user.permissions, Permission.MedicalRequestsExport)
  const tabs = useMemo(
    () =>
      visibleTabs({
        viewTeam: hasPermission(user.permissions, Permission.MedicalRequestsViewTeam),
        viewAll: hasPermission(user.permissions, Permission.MedicalRequestsViewAll),
        export: hasPermission(user.permissions, Permission.MedicalRequestsExport),
      }),
    [user.permissions],
  )
  const [query, setQuery] = useState<HubQuery>(() => readHubQuery(window.location.search, tabs, user.inTeam))
  const [selection, setSelection] = useState<Selection>(NOTHING_SELECTED)
  const [selectionFull, setSelectionFull] = useState(false)
  const [open, setOpen] = useState<TrackingItem | null>(null)
  const [groupName, setGroupName] = useState<string | null>(null)
  const [exporting, setExporting] = useState<ExportState>({ kind: 'idle' })
  const [printed, setPrinted] = useState<PrintedList | null>(null)
  const [printing, setPrinting] = useState<{ busy: boolean; error: string | null }>({ busy: false, error: null })

  // Replace, not push: filtering isn't a step Back should undo. Back to List on a request returns to this address.
  useEffect(() => {
    const search = writeHubQuery(query, tabs, user.inTeam)
    window.history.replaceState(null, '', `${appPaths.teamRequests}${search ? `?${search}` : ''}`)
    rememberListAddress('team', search)
  }, [query, tabs, user.inTeam])

  // Another list: rows chosen on the last one, and what was said about them, no longer apply.
  const showList = useCallback((change: (current: HubQuery) => HubQuery) => {
    setQuery(change)
    setSelection(NOTHING_SELECTED)
    setSelectionFull(false)
    setOpen(null)
    setExporting({ kind: 'idle' })
    setPrinting({ busy: false, error: null })
  }, [])
  const filter = useCallback((patch: Partial<HubQuery>) => showList((current) => ({ ...current, ...patch, page: 1 })), [showList])

  const today = localToday()
  const scope = scopeOf(query.tab)
  const dates = datesOf(query, today)
  const filters = filtersOf(query, today)
  const groupBy = groupOf(query)
  const listQuery = { ...filters, groupBy, sort: query.sort, page: query.page, pageSize: HUB_PAGE_SIZE }

  const options = useKept('options', (signal) => services.requests.filterOptions(signal))
  const dashboard = useKept(JSON.stringify([scope, dates]), (signal) => services.dashboard.get(scope, dates.from, dates.to, signal))
  // The answer is kept with whether it is grouped: groups and requests never stand in each other's table.
  const list = useKept(JSON.stringify(listQuery), async (signal) => ({ groupBy, list: await services.requests.list(listQuery, signal) }))

  const shown = list.value && list.value.groupBy === groupBy ? list.value.list : null
  const pageCount = shown ? Math.max(1, Math.ceil(shown.total / shown.pageSize)) : 1
  // A page past the end (requests moved on, or an old link): the last one that has rows.
  if (shown && !list.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }

  const closePreview = () => {
    const id = open?.id
    setOpen(null)
    // The panel returns the focus to the row that first opened it; the last one previewed is where the user is.
    window.setTimeout(() => (id === undefined ? undefined : document.getElementById(openButtonId(id))?.focus()))
  }

  const runExport = async (choice: ExportChoice) => {
    setExporting({ kind: 'running' })
    try {
      const file =
        choice === 'selected'
          ? await services.exports.selected(scope, [...selection.keys()], query.sort)
          : await services.exports.filtered(filters, query.sort)
      saveBlob(file.blob, file.fileName)
      setExporting({ kind: 'done', fileName: file.fileName })
    } catch (error) {
      setExporting({ kind: 'failed', message: describeProblem(error) })
    }
  }

  const print = async () => {
    setPrinting({ busy: true, error: null })
    try {
      if (selection.size > 0) {
        setPrinted({ rows: [...selection.values()], total: selection.size, filters: [ht('print.selected')] })
      } else {
        const named = (items: readonly { id: number; name: string }[] | undefined, id: number | null) => items?.find((item) => item.id === id)?.name
        setPrinted({
          ...(await loadPrintRows(services.requests, filters, query.sort)),
          filters: [
            printedDates(dates.from, dates.to),
            filters.q ? ht('print.search', { text: filters.q }) : undefined,
            named(options.value?.serviceTypes, query.serviceType),
            named(options.value?.clinics, query.clinicId),
            query.crewId ? (groupName ?? undefined) : undefined,
            query.status ? hubStatusLabel(query.status) : undefined,
          ].filter((line): line is string => line !== undefined),
        })
      }
      setPrinting({ busy: false, error: null })
    } catch (error) {
      setPrinting({ busy: false, error: describeProblem(error) })
    }
  }

  // Prints once the copy is on the page, then takes it away, so the browser's own Print shows the page again.
  useEffect(() => {
    if (!printed) {
      return undefined
    }
    const done = () => setPrinted(null)
    window.addEventListener('afterprint', done)
    window.print()
    return () => window.removeEventListener('afterprint', done)
  }, [printed])

  const clearSelection = () => {
    setSelection(NOTHING_SELECTED)
    setSelectionFull(false)
  }
  const openGroup = (group: TrackingGroup) => {
    setGroupName(group.name)
    filter(query.tab === 'crew' ? { crewId: group.key } : { clinicId: group.key })
  }
  const total = shown && !groupBy ? shown.total : null
  const inGroup = (query.tab === 'crew' && query.crewId) || (query.tab === 'clinic' && query.clinicId)
  const empty = <EmptyList query={query} />

  return (
    <div className="hub">
      <div className={printed ? 'print-hidden' : undefined}>
        <PageHeader title={ht('title')} icon={<ClipboardList size={24} aria-hidden="true" />} />
        <p className="hub__subtitle">{ht('subtitle')}</p>

        <DashboardTiles dashboard={dashboard} status={query.status} onApply={(status) => showList((current) => applyTile(current, status))} />
        <ScopeTabs inTeam={user.inTeam} query={query} tabs={tabs} onTab={(tab: HubTab) => showList((current) => switchTab(current, tab))} />

        <div className={`hub__layout${open ? ' hub__layout--open' : ''}`}>
          <div className="hub__main">
            <RequestFilters
              query={query}
              today={today}
              options={options.value}
              optionsError={options.error !== null}
              onChange={filter}
              onReset={() => showList(resetFilters)}
            />
            {query.tab === 'export' ? <ExportPanel total={total} selected={selection.size} state={exporting} onExport={runExport} /> : null}
            {inGroup ? (
              <div className="hub__group">
                <button type="button" className="button button--small print-hidden" onClick={() => filter({ crewId: null, clinicId: null })}>
                  <ArrowLeft size={15} aria-hidden="true" />
                  {ht(query.tab === 'crew' ? 'groups.backCrew' : 'groups.backClinic')}
                </button>
                <h2 className="hub__group-title">
                  {query.tab === 'crew'
                    ? ht('groups.openCrew', { name: groupName ?? shown?.items[0]?.crew.name ?? ht('groups.someCrew') })
                    : ht('groups.openClinic', {
                        name: options.value?.clinics.find((clinic) => clinic.id === query.clinicId)?.name ?? groupName ?? ht('groups.someClinic'),
                      })}
                </h2>
              </div>
            ) : null}
            {selection.size > 0 ? (
              <div className="hub__selection print-hidden" role="status">
                <span>{ht('selection.count', { count: selection.size })}</span>
                <button type="button" className="button button--small" onClick={clearSelection}>
                  {ht('selection.clear')}
                </button>
                {selectionFull ? <span className="hub__problem">{ht('selection.full', { count: MAX_SELECTED })}</span> : null}
              </div>
            ) : null}

            {list.error ? (
              <InfoCallout tone="danger" title={ht('table.loadFailed')}>
                <p>{list.error}</p>
                <button type="button" className="button button--small" onClick={list.retry}>
                  {ht('table.retry')}
                </button>
              </InfoCallout>
            ) : !shown ? (
              <p role="status">{ht('table.loading')}</p>
            ) : groupBy ? (
              <GroupedView
                list={shown}
                by={groupBy}
                busy={list.busy}
                onPage={(page) => setQuery({ ...query, page })}
                onOpen={openGroup}
                empty={empty}
              />
            ) : (
              <RequestsTable
                list={shown}
                busy={list.busy}
                sort={query.sort}
                onSort={(sort) => setQuery({ ...query, sort, page: 1 })}
                onPage={(page) => setQuery({ ...query, page })}
                selection={{
                  isSelected: (request) => selection.has(request.id),
                  onChange: (rows, selected) => {
                    const next = changeSelection(selection, rows, selected)
                    setSelection(next.selection)
                    setSelectionFull(next.full)
                  },
                }}
                openId={open?.id ?? null}
                onOpen={setOpen}
                empty={empty}
              />
            )}
          </div>
          {open ? <RequestPreviewPanel request={open} service={services.preview} onClose={closePreview} /> : null}
        </div>

        <footer className="hub__footer print-hidden">
          {canExport && query.tab !== 'export' ? <ExportButton total={total} selected={selection.size} state={exporting} onExport={runExport} /> : null}
          <button type="button" className="button" disabled={printing.busy || (selection.size === 0 && total === 0)} onClick={print}>
            <Printer size={16} aria-hidden="true" />
            {printing.busy ? ht('print.preparing') : selection.size > 0 ? ht('print.buttonSelected', { count: selection.size }) : ht('print.buttonAll')}
          </button>
          <button type="button" className="button button--primary hub__track" onClick={() => navigate(appPaths.track)}>
            <Search size={16} aria-hidden="true" />
            {ht('trackAnother')}
          </button>
        </footer>
        <ExportMessage state={exporting} />
        {printing.error ? (
          <p className="hub__problem" role="alert">
            {ht('print.failed', { message: printing.error })}
          </p>
        ) : null}
      </div>
      {printed ? <PrintList tab={ht(`tabs.${query.tab}`)} list={printed} /> : null}
    </div>
  )
}

function EmptyList({ query }: { query: HubQuery }) {
  const key = hasHubFilters(query) ? 'filtered' : query.tab === 'my' || query.tab === 'team' ? query.tab : 'other'
  return (
    <div className="hub__empty">
      <p className="hub__strong">{ht(`empty.${key}.title`)}</p>
      <p>{ht(`empty.${key}.text`)}</p>
    </div>
  )
}
