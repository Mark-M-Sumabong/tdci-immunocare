import { ClipboardList, FilePlus, Search, X } from 'lucide-react'
import { useEffect, useId, useMemo, useState, type MouseEvent } from 'react'
import { DataTable, type DataColumn } from '../../../components/data/DataTable.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import '../../../components/form/form.css'
import { PageHeader } from '../../../components/layout/PageHeader.tsx'
import { FilterTabs } from '../../../components/navigation/FilterTabs.tsx'
import { Pager } from '../../../components/navigation/Pager.tsx'
import { t } from '../../../i18n/i18n.ts'
import { appPaths, navigate } from '../../../routes/appRoute.ts'
import { rememberListAddress } from '../../../routes/listReturn.ts'
import { formatDate, formatMoment, formatTime } from '../create/format.ts'
import { formatDays, requestKindLabel, slaLabel, slaTone } from '../detail/detailText.ts'
import { describeProblem } from '../services/http.ts'
import { apiRequestListService, type RequestListService } from '../services/requestListService.ts'
import { statusLabel, statusTone } from '../statusConfig.ts'
import {
  REQUEST_LIST_MIN_SEARCH,
  REQUEST_LIST_PAGE_SIZE,
  REQUEST_LIST_SORTS,
  REQUEST_LIST_STATUSES,
  type RequestList,
  type RequestListItem,
  type RequestListSort,
  type RequestListStatus,
} from '../types/requestList.ts'
import './MyRequestsPage.css'

/** A text under `medicalRequests.list.*`. */
function lt(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.list.${key}`, options)
}

/** Waits this long after the last keystroke before searching. */
const SEARCH_DELAY_MS = 300

/** The list's state, kept in the address (?status=&search=&sort=&page=) so Back from a request returns to it. */
type ListState = {
  status: RequestListStatus
  search: string
  sort: RequestListSort
  page: number
}

function readState(): ListState {
  const params = new URLSearchParams(window.location.search)
  const status = params.get('status') as RequestListStatus | null
  const sort = params.get('sort') as RequestListSort | null
  const page = Number(params.get('page'))
  return {
    status: status && REQUEST_LIST_STATUSES.includes(status) ? status : 'all',
    search: params.get('search') ?? '',
    sort: sort && REQUEST_LIST_SORTS.includes(sort) ? sort : 'updated',
    page: Number.isInteger(page) && page > 1 ? page : 1,
  }
}

function writeState(state: ListState): void {
  const params = new URLSearchParams()
  if (state.status !== 'all') params.set('status', state.status)
  if (state.search.trim()) params.set('search', state.search.trim())
  if (state.sort !== 'updated') params.set('sort', state.sort)
  if (state.page > 1) params.set('page', String(state.page))
  const query = params.toString()
  // Replace, not push: filtering isn't a step Back should undo one keystroke at a time.
  window.history.replaceState(null, '', `${appPaths.myRequests}${query ? `?${query}` : ''}`)
  // Back to List on a request returns to this tab, search and page.
  rememberListAddress('my-requests', query)
}

/** A search shorter than the minimum isn't sent; the list then shows everything in the tab. */
function effectiveSearch(search: string): string | undefined {
  const text = search.trim()
  return text.length >= REQUEST_LIST_MIN_SEARCH ? text : undefined
}

type MyRequestsPageProps = {
  /** Opens Create Request; left out when the user may not create. */
  onCreateRequest?: () => void
  service?: RequestListService
}

/** The last answer and the query it answered (`key`), or the last failure. */
type Load = { kind: 'loading' } | { kind: 'loaded'; list: RequestList; key: string } | { kind: 'failed'; message: string }

/**
 * `/medical-requests/mine`: the requests the user created, drafts included (L1, L2). Status tabs with counts, a
 * search, a sort and Previous/Next paging. A row opens the request's detail page; a draft continues in the wizard
 * (the detail address hands a draft over to it). No outcome is shown here (L4).
 */
export function MyRequestsPage({ onCreateRequest, service = apiRequestListService }: MyRequestsPageProps) {
  const [state, setState] = useState<ListState>(readState)
  const [searchInput, setSearchInput] = useState(state.search)
  const [load, setLoad] = useState<Load>({ kind: 'loading' })
  const [retries, setRetries] = useState(0)
  const searchId = useId()
  const searchHintId = useId()
  const sortId = useId()

  // The search box updates the query after a pause; a new search starts on the first page.
  useEffect(() => {
    if (searchInput === state.search) {
      return
    }
    const timer = window.setTimeout(() => setState((current) => ({ ...current, search: searchInput, page: 1 })), SEARCH_DELAY_MS)
    return () => window.clearTimeout(timer)
  }, [searchInput, state.search])

  useEffect(() => writeState(state), [state])

  const { status, sort, page } = state
  const search = effectiveSearch(state.search)
  const key = JSON.stringify([status, search ?? null, sort, page])

  useEffect(() => {
    const controller = new AbortController()
    service
      .list(
        {
          scope: 'mine',
          status,
          search,
          sort,
          page,
          pageSize: REQUEST_LIST_PAGE_SIZE,
        },
        controller.signal,
      )
      .then((list) => {
        // A page past the end (e.g. after a request moved tabs): go back to the last one that has rows.
        if (list.items.length === 0 && page > 1) {
          setState((current) => ({
            ...current,
            page: Math.max(1, current.page - 1),
          }))
          return
        }
        setLoad({
          kind: 'loaded',
          list,
          key: JSON.stringify([status, search ?? null, sort, page]),
        })
      })
      .catch((error: unknown) => {
        if (!controller.signal.aborted) {
          setLoad({ kind: 'failed', message: describeProblem(error) })
        }
      })
    return () => controller.abort()
  }, [service, status, search, sort, page, retries])

  const list = load.kind === 'loaded' ? load.list : null
  // While a new query's answer is on the way, the old rows stay, dimmed.
  const busy = load.kind === 'loaded' && load.key !== key
  const columns = useMemo(() => buildColumns(), [])

  const tabs = useMemo(
    () =>
      REQUEST_LIST_STATUSES.map((id) => ({
        id,
        label: lt(`tabs.${id}`),
        count: list?.counts[id],
      })),
    [list],
  )

  const setStatus = (status: RequestListStatus) => setState((current) => ({ ...current, status, page: 1 }))
  const setSort = (sort: RequestListSort) => setState((current) => ({ ...current, sort, page: 1 }))
  const setPage = (page: number) => {
    setState((current) => ({ ...current, page }))
    window.scrollTo({ top: 0, behavior: 'smooth' })
  }
  const clearSearch = () => {
    setSearchInput('')
    setState((current) => ({ ...current, search: '', page: 1 }))
  }

  const tooShort = searchInput.trim().length > 0 && searchInput.trim().length < REQUEST_LIST_MIN_SEARCH

  return (
    <div className="my-requests">
      <PageHeader
        title={lt('title')}
        icon={<ClipboardList size={22} />}
        meta={<p className="my-requests__subtitle">{lt('subtitle')}</p>}
        actions={
          onCreateRequest ? (
            <button type="button" className="button button--primary" onClick={onCreateRequest}>
              <FilePlus size={16} aria-hidden="true" />
              {lt('createRequest')}
            </button>
          ) : null
        }
      />

      <div className="my-requests__toolbar">
        <div className="my-requests__search">
          <label className="visually-hidden" htmlFor={searchId}>
            {lt('searchLabel')}
          </label>
          <Search size={16} className="my-requests__search-icon" aria-hidden="true" />
          <input
            id={searchId}
            type="search"
            className="field__control my-requests__search-input"
            value={searchInput}
            placeholder={lt('searchPlaceholder')}
            maxLength={100}
            autoComplete="off"
            aria-describedby={tooShort ? searchHintId : undefined}
            onChange={(event) => setSearchInput(event.target.value)}
          />
          {searchInput ? (
            <button type="button" className="my-requests__search-clear" onClick={clearSearch} aria-label={lt('clearSearch')}>
              <X size={16} aria-hidden="true" />
            </button>
          ) : null}
          {tooShort ? (
            <p id={searchHintId} className="my-requests__search-hint">
              {lt('searchTooShort', { count: REQUEST_LIST_MIN_SEARCH })}
            </p>
          ) : null}
        </div>

        <div className="my-requests__sort">
          <label htmlFor={sortId}>{lt('sortLabel')}</label>
          <select id={sortId} className="field__control" value={state.sort} onChange={(event) => setSort(event.target.value as RequestListSort)}>
            {REQUEST_LIST_SORTS.map((sort) => (
              <option key={sort} value={sort}>
                {lt(`sort.${sort}`)}
              </option>
            ))}
          </select>
        </div>
      </div>

      <FilterTabs
        className="my-requests__tabs"
        tabs={tabs}
        activeId={state.status}
        onChange={setStatus}
        label={lt('tabsLabel')}
        countText={(count) => lt('count', { count })}
      />

      {load.kind === 'failed' ? (
        <InfoCallout tone="danger" title={lt('loadFailed')}>
          <p>{load.message}</p>
          <button type="button" className="button button--small" onClick={() => setRetries((count) => count + 1)}>
            {lt('retry')}
          </button>
        </InfoCallout>
      ) : list === null ? (
        <p className="my-requests__loading" role="status">
          {lt('loading')}
        </p>
      ) : (
        <>
          <p className="visually-hidden" role="status">
            {busy ? lt('loading') : lt('count', { count: list.items.length })}
          </p>
          <DataTable
            rows={list.items}
            columns={columns}
            rowKey={(item) => item.id}
            caption={lt('caption')}
            busy={busy}
            empty={<EmptyState list={list} search={search} status={state.status} onCreateRequest={onCreateRequest} />}
          />
          <Pager
            page={list.page}
            hasMore={list.hasMore}
            onPage={setPage}
            label={lt('pagesLabel')}
            previousText={lt('previous')}
            nextText={lt('next')}
            pageText={(page) => lt('page', { page })}
            disabled={busy}
          />
        </>
      )}
    </div>
  )
}

function EmptyState({
  list,
  search,
  status,
  onCreateRequest,
}: {
  list: RequestList
  search: string | undefined
  status: RequestListStatus
  onCreateRequest?: () => void
}) {
  if (search) {
    return (
      <>
        <p className="my-requests__empty-title">{lt('empty.search.title')}</p>
        <p>{lt('empty.search.text', { search })}</p>
      </>
    )
  }
  if (status !== 'all' && list.counts.all > 0) {
    return (
      <>
        <p className="my-requests__empty-title">{lt('empty.tab.title')}</p>
        <p>{lt('empty.tab.text')}</p>
      </>
    )
  }
  return (
    <>
      <p className="my-requests__empty-title">{lt('empty.none.title')}</p>
      <p>{lt('empty.none.text')}</p>
      {onCreateRequest ? (
        <button type="button" className="button button--primary my-requests__empty-action" onClick={onCreateRequest}>
          <FilePlus size={16} aria-hidden="true" />
          {lt('createRequest')}
        </button>
      ) : null}
    </>
  )
}

/** Opens a row in the app for a plain click; Ctrl/Cmd-click and middle-click still open a new browser tab. */
function follow(event: MouseEvent<HTMLAnchorElement>, href: string) {
  if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) {
    return
  }
  event.preventDefault()
  navigate(href)
}

function SlaCell({ sla, status }: Pick<RequestListItem, 'sla' | 'status'>) {
  if (!sla) {
    return <span className="my-requests__muted">{status === 'Draft' || status === 'PendingApproval' ? lt('slaNotStarted') : lt('noSla')}</span>
  }
  const days = sla.remainingDays === null ? null : formatDays(sla.remainingDays)
  return (
    <div className="my-requests__stack">
      <StatusBadge label={slaLabel(sla.status)} tone={slaTone(sla.status)} />
      {days !== null ? (
        <span className={sla.overdue ? 'my-requests__overdue' : 'my-requests__muted'}>
          {sla.overdue ? t('medicalRequests.detail.summary.overdueDays', { days }) : t('medicalRequests.detail.summary.remainingDays', { days })}
        </span>
      ) : null}
    </div>
  )
}

/** The list's columns (L3). Built in the component, so the texts come from the current language. */
function buildColumns(): readonly DataColumn<RequestListItem>[] {
  return [
    {
      id: 'request',
      header: lt('columns.request'),
      primary: true,
      cell: (item) => {
        // A draft's detail address hands it over to the wizard (the frame answers a draft reference).
        const href = appPaths.request(item.id)
        return (
          <div className="my-requests__stack">
            <a href={href} onClick={(event) => follow(event, href)}>
              {item.number}
            </a>
            <span className="my-requests__muted">
              {item.isDraft ? lt('draftHint') : requestKindLabel(item.requestType.kind, item.requestType.otherText)}
            </span>
          </div>
        )
      },
    },
    {
      id: 'crew',
      header: lt('columns.crew'),
      cell: (item) => (
        <div className="my-requests__stack">
          <span className="my-requests__strong">{item.crew.name}</span>
          <span className="my-requests__muted">{item.crew.code}</span>
        </div>
      ),
    },
    {
      id: 'purpose',
      header: lt('columns.purpose'),
      cell: (item) => (
        <div className="my-requests__stack">
          <span>{item.purpose}</span>
          {item.vesselName ? <span className="my-requests__muted">{item.vesselName}</span> : null}
        </div>
      ),
    },
    {
      id: 'status',
      header: lt('columns.status'),
      cell: (item) => <StatusBadge label={statusLabel(item.status)} tone={statusTone(item.status)} />,
    },
    {
      id: 'clinic',
      header: lt('columns.clinic'),
      cell: (item) =>
        item.clinic ? (
          <div className="my-requests__stack">
            <span>{item.clinic.name}</span>
            {item.clinic.appointmentDate ? (
              <span className="my-requests__muted">
                {formatDate(item.clinic.appointmentDate)}
                {item.clinic.appointmentTime ? `, ${formatTime(item.clinic.appointmentTime.slice(0, 5))}` : ''}
              </span>
            ) : null}
          </div>
        ) : (
          <span className="my-requests__muted">{lt('noClinic')}</span>
        ),
    },
    {
      id: 'sla',
      header: lt('columns.sla'),
      cell: (item) => <SlaCell sla={item.sla} status={item.status} />,
    },
    {
      id: 'updated',
      header: lt('columns.updated'),
      cell: (item) => <span className="my-requests__muted">{formatMoment(item.updatedAt)}</span>,
    },
  ]
}
