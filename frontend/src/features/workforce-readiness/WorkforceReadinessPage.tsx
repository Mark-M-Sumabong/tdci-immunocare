import { Download, UsersRound } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { useSession } from '../../auth/sessionContext.ts'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../components/layout/PageHeader.tsx'
import { appPaths, onAddressChange } from '../../routes/appRoute.ts'
import { saveBlob } from '../../utils/saveBlob.ts'
import { describeProblem } from '../medical-requests/services/http.ts'
import { localToday } from '../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
import { openButtonId } from './openButton.ts'
import { apiWorkforceServices, type WorkforceServices } from './services/index.ts'
import { VesselsCard } from './VesselsCard.tsx'
import { BlockersCard, JoiningWeeksCard, ReadinessDonutCard } from './WorkforceCharts.tsx'
import { WorkforceFilterBar } from './WorkforceFilterBar.tsx'
import {
  applyFigure,
  clearFilters,
  DEFAULT_SORT,
  filtersOf,
  hasFilters,
  isWeekShown,
  PAGE_SIZE,
  readWorkforceQuery,
  vesselFigure,
  weekFigure,
  writeWorkforceQuery,
  type WorkforceQuery,
} from './workforceQuery.ts'
import { WorkforcePanel } from './WorkforcePanel.tsx'
import { workforceRights } from './workforceRights.ts'
import { WorkforceTable } from './WorkforceTable.tsx'
import { WorkforceTiles } from './WorkforceTiles.tsx'
import { wt } from './workforceText.ts'
import '../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import './WorkforceReadinessPage.css'

type WorkforceReadinessPageProps = {
  /** Opens the request wizard for a crew member (W-4). */
  onRequestMedical: (crewId: number) => void
  services?: WorkforceServices
}

/**
 * `/workforce-readiness`: who can join, who can't, and why (docs/architecture/workforce-readiness.md, Part B). The filters,
 * sort, page and open panel live in the address. Every rule is the server's; nothing is worked out here.
 */
export function WorkforceReadinessPage({ onRequestMedical, services = apiWorkforceServices }: WorkforceReadinessPageProps) {
  const { user } = useSession()
  const rights = useMemo(() => workforceRights(user.permissions), [user.permissions])
  /** What the last export did. */
  const [message, setMessage] = useState<{ kind: 'working' | 'done' | 'failed'; text: string } | null>(null)
  const [query, setQuery] = useState<WorkforceQuery>(() => readWorkforceQuery(window.location.search))

  // Replace, not push: filtering isn't a step Back should undo.
  useEffect(() => {
    const search = writeWorkforceQuery(query)
    window.history.replaceState(null, '', `${appPaths.workforce}${search ? `?${search}` : ''}`)
  }, [query])

  // A link to this page while it is open, e.g. its own menu item.
  useEffect(
    () =>
      onAddressChange(() => {
        if (window.location.pathname.startsWith(appPaths.workforce)) {
          setQuery(readWorkforceQuery(window.location.search))
        }
      }),
    [],
  )

  // Another list: whoever was open may not be on it.
  const showList = useCallback((change: (current: WorkforceQuery) => WorkforceQuery) => {
    setQuery((current) => ({ ...change(current), page: 1, crewId: null }))
    setMessage(null)
  }, [])
  const filter = useCallback((patch: Partial<WorkforceQuery>) => showList((current) => ({ ...current, ...patch })), [showList])

  const summary = useKept('summary', (signal) => services.summary(signal))
  const options = useKept('options', (signal) => services.filterOptions(signal))
  // The company's today once known: it can differ from this computer's.
  const today = summary.value?.today ?? localToday()
  const filters = filtersOf(query, today)
  const listQuery = { ...filters, sort: query.sort, page: query.page, pageSize: PAGE_SIZE }
  const list = useKept(JSON.stringify(listQuery), (signal) => services.list(listQuery, signal))

  const shown = list.value
  const pageCount = shown ? Math.max(1, Math.ceil(shown.total / shown.pageSize)) : 1
  // A page past the end (an old link, or fewer crew now): the last one that has rows.
  if (shown && !list.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }
  const empty = hasFilters(query) ? 'table.emptyFiltered' : 'table.empty'
  const figures = summary.value

  const closePanel = () => {
    const id = query.crewId
    setQuery({ ...query, crewId: null })
    // The panel returns the focus to the row that first opened it; the last one opened is where the user is.
    window.setTimeout(() => (id === null ? undefined : document.getElementById(openButtonId(id))?.focus()))
  }
  const exportList = async () => {
    setMessage({ kind: 'working', text: wt('export.working') })
    try {
      const { blob, fileName } = await services.exportList(filters, query.sort)
      saveBlob(blob, fileName)
      setMessage({ kind: 'done', text: wt('export.done', { name: fileName }) })
    } catch (error) {
      setMessage({ kind: 'failed', text: wt('export.failed', { message: describeProblem(error) }) })
    }
  }

  return (
    <div className="hub workforce">
      <PageHeader title={wt('title')} icon={<UsersRound size={24} aria-hidden="true" />} />
      <p className="hub__subtitle">{wt('subtitle')}</p>

      <WorkforceTiles
        summary={summary}
        query={query}
        onApply={(preset) => showList((current) => applyFigure(current, { preset }))}
        onShowOverdue={() => showList((current) => applyFigure(current, { onJoining: 'overdue' }))}
      />
      {figures ? (
        <div className="workforce__cards">
          <ReadinessDonutCard summary={figures} />
          <BlockersCard blockers={figures.blockers} />
          <JoiningWeeksCard
            weeks={figures.weeks}
            isShown={(week) => isWeekShown(query, week)}
            // Choosing the week or vessel shown now takes the filter away again.
            onChoose={(week) => showList((current) => (isWeekShown(current, week) ? clearFilters(current) : applyFigure(current, weekFigure(week))))}
          />
          <VesselsCard
            vessels={figures.vessels}
            shownId={query.joiningVesselId}
            onChoose={(vessel) =>
              showList((current) => (current.joiningVesselId === vessel.vessel.id ? clearFilters(current) : applyFigure(current, vesselFigure(vessel))))
            }
          />
        </div>
      ) : null}

      <div className={`hub__layout${query.crewId ? ' hub__layout--open' : ''}`}>
        <section className="hub__main" aria-label={wt('table.caption')}>
          <div className="workforce__list-head">
            <h2 className="hub__group-title">{wt('table.title')}</h2>
            <div className="workforce__badges">
              {query.sort !== DEFAULT_SORT ? (
                <button type="button" className="button button--small" onClick={() => filter({ sort: DEFAULT_SORT })}>
                  {wt('table.attentionFirst')}
                </button>
              ) : null}
              {rights.export ? (
                <button type="button" className="button button--small" disabled={!shown || shown.total === 0 || message?.kind === 'working'} onClick={() => void exportList()}>
                  <Download size={15} aria-hidden="true" />
                  {wt('export.button')}
                </button>
              ) : null}
            </div>
          </div>
          <div role="status">{message ? <p className={message.kind === 'failed' ? 'hub__problem' : 'hub__note'}>{message.text}</p> : null}</div>
          <WorkforceFilterBar
            query={query}
            today={today}
            options={options.value}
            optionsError={options.error !== null}
            onChange={filter}
            onReset={() => showList(clearFilters)}
          />
          {list.error ? (
            <InfoCallout tone="danger" title={wt('table.loadFailed')}>
              <p>{list.error}</p>
              <button type="button" className="button button--small" onClick={list.retry}>
                {wt('retry')}
              </button>
            </InfoCallout>
          ) : !shown ? (
            <p role="status">{wt('table.loading')}</p>
          ) : (
            <WorkforceTable
              list={shown}
              busy={list.busy}
              sort={query.sort}
              onSort={(sort) => filter({ sort })}
              onPage={(page) => setQuery({ ...query, page, crewId: null })}
              openId={query.crewId}
              onOpen={(crew) => setQuery({ ...query, crewId: crew.crewId })}
              empty={
                <div className="hub__empty">
                  <p className="hub__strong">{wt(`${empty}.title`)}</p>
                  <p>{wt(`${empty}.text`)}</p>
                </div>
              }
            />
          )}
        </section>
        {query.crewId ? (
          <WorkforcePanel
            key={query.crewId}
            crewId={query.crewId}
            row={shown?.items.find((crew) => crew.crewId === query.crewId) ?? null}
            rights={rights}
            service={services}
            onClose={closePanel}
            onRequestMedical={onRequestMedical}
          />
        ) : null}
      </div>
    </div>
  )
}
