import { BadgeCheck, Search, X } from 'lucide-react'
import { useEffect, useId, useMemo, useState, type MouseEvent } from 'react'
import { DataTable, type DataColumn } from '../../../components/data/DataTable.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import '../../../components/form/form.css'
import { PageHeader } from '../../../components/layout/PageHeader.tsx'
import { FilterTabs } from '../../../components/navigation/FilterTabs.tsx'
import { Pager } from '../../../components/navigation/Pager.tsx'
import { t } from '../../../i18n/i18n.ts'
import { appPaths, navigate } from '../../../routes/appRoute.ts'
import { listAddress, rememberListAddress } from '../../../routes/listReturn.ts'
import { formatDate } from '../create/format.ts'
import { formatDays, requestKindLabel } from '../detail/detailText.ts'
import { PriorityBadge } from '../PriorityBadge.tsx'
import { ApiProblem, describeProblem } from '../services/http.ts'
import { apiRequestListService, type RequestListService } from '../services/requestListService.ts'
import {
  APPROVALS_PRIORITIES,
  APPROVALS_SORTS,
  REQUEST_LIST_MIN_SEARCH,
  REQUEST_LIST_PAGE_SIZE,
  type ApprovalsCounts,
  type ApprovalsPriority,
  type ApprovalsSort,
  type RequestList,
  type RequestListItem,
} from '../types/requestList.ts'
import './MyRequestsPage.css'
import './ApprovalsPage.css'

/** A text under `medicalRequests.approvals.*`. */
function at(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.approvals.${key}`, options)
}

/** A text shared with My Requests, under `medicalRequests.list.*`. */
function lt(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.list.${key}`, options)
}

/** Waits this long after the last keystroke before searching. */
const SEARCH_DELAY_MS = 300

/** The queue's state, kept in the address (?priority=&search=&sort=&page=) so Back to List returns to it (A6). */
type QueueState = {
  priority: ApprovalsPriority
  search: string
  sort: ApprovalsSort
  page: number
}

function readState(): QueueState {
  const params = new URLSearchParams(window.location.search)
  const priority = params.get('priority') as ApprovalsPriority | null
  const sort = params.get('sort') as ApprovalsSort | null
  const page = Number(params.get('page'))
  return {
    priority: priority && APPROVALS_PRIORITIES.includes(priority) ? priority : 'all',
    search: params.get('search') ?? '',
    sort: sort && APPROVALS_SORTS.includes(sort) ? sort : 'priority',
    page: Number.isInteger(page) && page > 1 ? page : 1,
  }
}

function writeState(state: QueueState): void {
  const params = new URLSearchParams()
  if (state.priority !== 'all') params.set('priority', state.priority)
  if (state.search.trim()) params.set('search', state.search.trim())
  if (state.sort !== 'priority') params.set('sort', state.sort)
  if (state.page > 1) params.set('page', String(state.page))
  const query = params.toString()
  // Replace, not push: filtering isn't a step Back should undo one keystroke at a time.
  window.history.replaceState(null, '', `${appPaths.approvals}${query ? `?${query}` : ''}`)
  rememberListAddress('approvals', query)
}

/** A search shorter than the minimum isn't sent; the queue then shows everything in the tab. */
function effectiveSearch(search: string): string | undefined {
  const text = search.trim()
  return text.length >= REQUEST_LIST_MIN_SEARCH ? text : undefined
}

type Queue = RequestList<ApprovalsCounts>

/** The last answer and the query it answered (`key`), the refusal, or the last failure. */
type Load =
  | { kind: 'loading' }
  | { kind: 'loaded'; list: Queue; key: string }
  | { kind: 'forbidden' }
  | { kind: 'failed'; message: string }

type ApprovalsPageProps = {
  service?: RequestListService
}

/**
 * `/medical-requests/approvals`: the requests waiting for approval that someone else submitted (A1). Priority tabs
 * with counts (A2), most urgent and oldest first (A3), a search and Previous/Next paging (A7). A row opens the
 * request's detail page, which leads back here (A6); deciding happens there, never from the list (A5).
 */
export function ApprovalsPage({ service = apiRequestListService }: ApprovalsPageProps) {
  const [state, setState] = useState<QueueState>(readState)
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

  const { priority, sort, page } = state
  const search = effectiveSearch(state.search)
  const key = JSON.stringify([priority, search ?? null, sort, page])

  useEffect(() => {
    const controller = new AbortController()
    service
      .approvals({ priority, search, sort, page, pageSize: REQUEST_LIST_PAGE_SIZE }, controller.signal)
      .then((list) => {
        // A page past the end (e.g. after requests were decided): go back to the last one that has rows.
        if (list.items.length === 0 && page > 1) {
          setState((current) => ({ ...current, page: Math.max(1, current.page - 1) }))
          return
        }
        setLoad({ kind: 'loaded', list, key: JSON.stringify([priority, search ?? null, sort, page]) })
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) {
          return
        }
        setLoad(error instanceof ApiProblem && error.kind === 'forbidden' ? { kind: 'forbidden' } : { kind: 'failed', message: describeProblem(error) })
      })
    return () => controller.abort()
  }, [service, priority, search, sort, page, retries])

  const list = load.kind === 'loaded' ? load.list : null
  // While a new query's answer is on the way, the old rows stay, dimmed.
  const busy = load.kind === 'loaded' && load.key !== key
  const columns = useMemo(() => buildColumns(), [])

  const tabs = useMemo(
    () => APPROVALS_PRIORITIES.map((id) => ({ id, label: at(`tabs.${id}`), count: list?.counts[id] })),
    [list],
  )

  const setPriority = (priority: ApprovalsPriority) => setState((current) => ({ ...current, priority, page: 1 }))
  const setSort = (sort: ApprovalsSort) => setState((current) => ({ ...current, sort, page: 1 }))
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
    <div className="my-requests approvals">
      <PageHeader title={at('title')} icon={<BadgeCheck size={22} />} meta={<p className="my-requests__subtitle">{at('subtitle')}</p>} />

      {load.kind === 'forbidden' ? (
        <InfoCallout tone="warning" title={at('title')}>
          <p>{at('forbidden')}</p>
        </InfoCallout>
      ) : (
        <>
          <div className="my-requests__toolbar">
            <div className="my-requests__search">
              <label className="visually-hidden" htmlFor={searchId}>
                {at('searchLabel')}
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
              <select id={sortId} className="field__control" value={state.sort} onChange={(event) => setSort(event.target.value as ApprovalsSort)}>
                {APPROVALS_SORTS.map((sort) => (
                  <option key={sort} value={sort}>
                    {at(`sort.${sort}`)}
                  </option>
                ))}
              </select>
            </div>
          </div>

          <FilterTabs
            className="my-requests__tabs"
            tabs={tabs}
            activeId={state.priority}
            onChange={setPriority}
            label={at('tabsLabel')}
            countText={(count) => lt('count', { count })}
          />

          {load.kind === 'failed' ? (
            <InfoCallout tone="danger" title={at('loadFailed')}>
              <p>{load.message}</p>
              <button type="button" className="button button--small" onClick={() => setRetries((count) => count + 1)}>
                {lt('retry')}
              </button>
            </InfoCallout>
          ) : list === null ? (
            <p className="my-requests__loading" role="status">
              {at('loading')}
            </p>
          ) : (
            <>
              <p className="visually-hidden" role="status">
                {busy ? at('loading') : lt('count', { count: list.items.length })}
              </p>
              <DataTable
                rows={list.items}
                columns={columns}
                rowKey={(item) => item.id}
                caption={at('caption')}
                busy={busy}
                empty={<EmptyState list={list} search={search} priority={state.priority} />}
              />
              <Pager
                page={list.page}
                hasMore={list.hasMore}
                onPage={setPage}
                label={at('pagesLabel')}
                previousText={lt('previous')}
                nextText={lt('next')}
                pageText={(page) => lt('page', { page })}
                disabled={busy}
              />
            </>
          )}
        </>
      )}
    </div>
  )
}

/** A8: no matches, an empty tab, or nothing waiting; the last also points to the user's own waiting requests. */
function EmptyState({ list, search, priority }: { list: Queue; search: string | undefined; priority: ApprovalsPriority }) {
  if (search) {
    return (
      <>
        <p className="my-requests__empty-title">{at('empty.search.title')}</p>
        <p>{at('empty.search.text', { search })}</p>
      </>
    )
  }
  if (priority !== 'all' && list.counts.all > 0) {
    return (
      <>
        <p className="my-requests__empty-title">{at('empty.tab.title')}</p>
        <p>{at('empty.tab.text')}</p>
      </>
    )
  }
  const own = list.counts.ownPending
  const myRequests = listAddress('my-requests')
  return (
    <>
      <p className="my-requests__empty-title">{at('empty.none.title')}</p>
      <p>{at('empty.none.text')}</p>
      {own > 0 ? (
        <div className="approvals__own">
          <p>{at('empty.ownPending', { count: own })}</p>
          <a href={myRequests} onClick={(event) => follow(event, myRequests)}>
            {at('empty.openMyRequests')}
          </a>
        </div>
      ) : null}
    </>
  )
}

/** Opens a link in the app for a plain click; Ctrl/Cmd-click and middle-click still open a new browser tab. */
function follow(event: MouseEvent<HTMLAnchorElement>, href: string) {
  if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) {
    return
  }
  event.preventDefault()
  navigate(href)
}

/** The queue's columns (A4). Built in the component, so the texts come from the current language. */
function buildColumns(): readonly DataColumn<RequestListItem>[] {
  return [
    {
      id: 'request',
      header: at('columns.request'),
      primary: true,
      cell: (item) => {
        // The marker makes the detail page's breadcrumb and Back to List lead back here (A6).
        const href = appPaths.request(item.id, 'approvals')
        return (
          <div className="my-requests__stack">
            <a href={href} onClick={(event) => follow(event, href)}>
              {item.number}
            </a>
            <span className="my-requests__muted">{requestKindLabel(item.requestType.kind, item.requestType.otherText)}</span>
          </div>
        )
      },
    },
    {
      id: 'crew',
      header: at('columns.crew'),
      cell: (item) => (
        <div className="my-requests__stack">
          <span className="my-requests__strong">{item.crew.name}</span>
          <span className="my-requests__muted">{item.crew.code}</span>
        </div>
      ),
    },
    {
      id: 'purpose',
      header: at('columns.purpose'),
      cell: (item) => (
        <div className="my-requests__stack">
          <span>{item.purpose}</span>
          {item.vesselName ? <span className="my-requests__muted">{item.vesselName}</span> : null}
        </div>
      ),
    },
    {
      id: 'priority',
      header: at('columns.priority'),
      cell: (item) => <PriorityBadge priority={item.priority} />,
    },
    {
      id: 'requested-by',
      header: at('columns.requestedBy'),
      cell: (item) => (
        <div className="my-requests__stack">
          <span>{item.requestedBy.name ?? at('unknownRequester')}</span>
          {item.requestedBy.unit ? <span className="my-requests__muted">{item.requestedBy.unit}</span> : null}
        </div>
      ),
    },
    {
      id: 'waiting',
      header: at('columns.waiting'),
      cell: (item) =>
        item.waitingWorkingDays === null ? (
          <span className="my-requests__muted">—</span>
        ) : (
          <span>{at('waitingDays', { count: item.waitingWorkingDays, days: formatDays(item.waitingWorkingDays) })}</span>
        ),
    },
    {
      id: 'target',
      header: at('columns.target'),
      cell: (item) => <span>{formatDate(item.targetDate)}</span>,
    },
  ]
}
