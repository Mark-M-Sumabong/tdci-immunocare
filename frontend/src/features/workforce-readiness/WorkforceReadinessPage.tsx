import { UsersRound } from 'lucide-react'
import { useCallback, useEffect, useState } from 'react'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../components/layout/PageHeader.tsx'
import { appPaths, onAddressChange } from '../../routes/appRoute.ts'
import { localToday } from '../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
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
import { WorkforceTable } from './WorkforceTable.tsx'
import { WorkforceTiles } from './WorkforceTiles.tsx'
import { wt } from './workforceText.ts'
import '../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import './WorkforceReadinessPage.css'

/**
 * `/workforce-readiness`: who can join, who can't, and why (docs/architecture/workforce-readiness.md, B1). The filters,
 * sort and page live in the address. Every rule is the server's; nothing is worked out here.
 */
export function WorkforceReadinessPage({ services = apiWorkforceServices }: { services?: WorkforceServices }) {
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

  const showList = useCallback((change: (current: WorkforceQuery) => WorkforceQuery) => setQuery((current) => ({ ...change(current), page: 1 })), [])
  const filter = useCallback((patch: Partial<WorkforceQuery>) => showList((current) => ({ ...current, ...patch })), [showList])

  const summary = useKept('summary', (signal) => services.summary(signal))
  const options = useKept('options', (signal) => services.filterOptions(signal))
  // The company's today once known: it can differ from this computer's.
  const today = summary.value?.today ?? localToday()
  const listQuery = { ...filtersOf(query, today), sort: query.sort, page: query.page, pageSize: PAGE_SIZE }
  const list = useKept(JSON.stringify(listQuery), (signal) => services.list(listQuery, signal))

  const shown = list.value
  const pageCount = shown ? Math.max(1, Math.ceil(shown.total / shown.pageSize)) : 1
  // A page past the end (an old link, or fewer crew now): the last one that has rows.
  if (shown && !list.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }
  const empty = hasFilters(query) ? 'table.emptyFiltered' : 'table.empty'
  const figures = summary.value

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

      <section className="hub__main" aria-label={wt('table.caption')}>
        <div className="workforce__list-head">
          <h2 className="hub__group-title">{wt('table.title')}</h2>
          {query.sort !== DEFAULT_SORT ? (
            <button type="button" className="button button--small" onClick={() => filter({ sort: DEFAULT_SORT })}>
              {wt('table.attentionFirst')}
            </button>
          ) : null}
        </div>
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
            onPage={(page) => setQuery({ ...query, page })}
            empty={
              <div className="hub__empty">
                <p className="hub__strong">{wt(`${empty}.title`)}</p>
                <p>{wt(`${empty}.text`)}</p>
              </div>
            }
          />
        )}
      </section>
    </div>
  )
}
