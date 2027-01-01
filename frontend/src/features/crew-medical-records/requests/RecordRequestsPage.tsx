import { ClipboardList, ClipboardPlus } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { useSession } from '../../../auth/sessionContext.ts'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../../components/layout/PageHeader.tsx'
import { FilterTabs } from '../../../components/navigation/FilterTabs.tsx'
import { appPaths, navigate, onAddressChange } from '../../../routes/appRoute.ts'
import { formatCount } from '../../../utils/format.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import { localToday } from '../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { CloseUpdateDialog } from '../hub/CloseUpdateDialog.tsx'
import { recordRights } from '../hub/recordRights.ts'
import { ht, rt } from '../hub/recordsText.ts'
import { RequestRecordUpdateDialog } from '../hub/RequestRecordUpdateDialog.tsx'
import { apiRecordRequestServices, type RecordRequestServices } from '../services/index.ts'
import type { CrewRecordRow } from '../types.ts'
import { NewRequestDialog } from './NewRequestDialog.tsx'
import { ReassignDialog } from './ReassignDialog.tsx'
import { hasFilters, listParameters, readRequestQuery, showView, writeRequestQuery, type RequestQuery } from './requestQuery.ts'
import { RequestsFilters } from './RequestsFilters.tsx'
import { RequestsTable, type RequestAction } from './RequestsTable.tsx'
import { qt } from './requestText.ts'
import { RequestTiles } from './RequestTiles.tsx'
import { REQUEST_VIEWS, type RecordRequestRow } from './types.ts'
import '../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../hub/CrewMedicalRecordsPage.css'
import './RecordRequestsPage.css'

type OpenDialog = { kind: 'new' } | { kind: 'ask'; crew: CrewRecordRow } | { kind: RequestAction; row: RecordRequestRow } | null

/**
 * `/crew-medical-records/requests`: Record Requests (docs/architecture/record-requests.md, Part A2). The view, filters and
 * page live in the address. Which rows there are and what can be done with each is the server's answer.
 */
export function RecordRequestsPage({ services = apiRecordRequestServices }: { services?: RecordRequestServices }) {
  const { user } = useSession()
  const rights = useMemo(() => recordRights(user.permissions), [user.permissions])
  const today = localToday()
  const [query, setQuery] = useState<RequestQuery>(() => readRequestQuery(window.location.search))
  const [dialog, setDialog] = useState<OpenDialog>(null)
  const [message, setMessage] = useState<string | null>(null)
  // Goes up when a request changed: the list and the counts are loaded again.
  const [version, setVersion] = useState(0)

  // Replace, not push: filtering isn't a step Back should undo.
  useEffect(() => {
    const search = writeRequestQuery(query)
    window.history.replaceState(null, '', `${appPaths.crewRequests}${search ? `?${search}` : ''}`)
  }, [query])

  // A notice in the bell, opened while the page is.
  useEffect(
    () =>
      onAddressChange(() => {
        if (window.location.pathname.startsWith(appPaths.crewRequests)) {
          setQuery(readRequestQuery(window.location.search))
        }
      }),
    [],
  )

  const show = useCallback((change: (current: RequestQuery) => RequestQuery) => {
    setQuery((current) => ({ ...change(current), page: 1, markedId: null }))
    setMessage(null)
  }, [])
  const filter = useCallback((patch: Partial<RequestQuery>) => show((current) => ({ ...current, ...patch })), [show])

  const parameters = listParameters(query)
  const options = useKept(`options-${version}`, (signal) => services.requests.options(signal))
  const list = useKept(JSON.stringify([parameters, version]), (signal) => services.requests.list(parameters, signal).then((answer) => ({ view: query.view, answer })))
  const shown = list.value?.answer
  const pageCount = shown ? Math.max(1, Math.ceil(shown.total / shown.pageSize)) : 1
  // A page past the end (an old link, or fewer rows now): the last one that has rows.
  if (shown && !list.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }

  const changed = (text: string) => {
    setDialog(null)
    setMessage(text)
    setVersion((current) => current + 1)
  }
  // As on the hub: with clinical access the update is prepared; without it a colleague is asked (C-10).
  const startFor = (crew: CrewRecordRow) => {
    setDialog(rights.startUpdate ? null : { kind: 'ask', crew })
    if (rights.startUpdate) navigate(appPaths.crewRecordUpdateNew({ crewId: crew.crewId }))
  }

  const waiting = options.value?.waitingForMyApproval ?? 0
  const filtered = hasFilters(query)
  const empty = filtered ? 'filtered' : query.view
  return (
    <div className="hub records record-requests">
      <div>
        <PageHeader
          title={qt('title')}
          icon={<ClipboardList size={24} aria-hidden="true" />}
          breadcrumbs={[
            { id: 'records', label: ht('title'), href: appPaths.crewRecords },
            { id: 'requests', label: qt('title') },
          ]}
          breadcrumbLabel={qt('breadcrumb')}
          onNavigate={navigate}
          actions={
            rights.requestUpdate ? (
              <button type="button" className="button button--primary" onClick={() => setDialog({ kind: 'new' })}>
                <ClipboardPlus size={16} aria-hidden="true" />
                {qt('create.button')}
              </button>
            ) : undefined
          }
        />
        <p className="hub__subtitle">{qt('subtitle')}</p>
        <RequestTiles counts={options.value?.counts ?? null} busy={options.busy} query={query} onShow={(next) => show(() => next)} />
        <div role="status">{message ? <p className="hub__note">{message}</p> : null}</div>
        <section className="hub__main" aria-label={qt('title')}>
          <FilterTabs
            tabs={REQUEST_VIEWS.map((id) => ({ id, label: qt(`views.${id}`) }))}
            activeId={query.view}
            // Another view keeps the filters; a closed request is never overdue.
            onChange={(view) => filter(view === 'closed' ? { view, overdue: false } : { view })}
            label={qt('views.label')}
          />
          {query.view === 'mine' && waiting > 0 ? (
            <p className="record-requests__approvals">
              {qt('approvals', { count: waiting, formatted: formatCount(waiting) })}{' '}
              <a href={appPaths.crewRecordApprovals} onClick={(event) => followLink(event, appPaths.crewRecordApprovals)}>
                {qt('approvalsLink')}
              </a>
            </p>
          ) : null}
          <RequestsFilters query={query} options={options.value} onChange={filter} onReset={() => show((current) => showView(current.view))} />
          {options.error ? (
            <p className="field__hint" role="status">
              {qt('tiles.failed')}
            </p>
          ) : null}
          {list.error ? (
            <InfoCallout tone="danger" title={qt('loadFailed')}>
              <p>{list.error}</p>
              <button type="button" className="button button--small" onClick={list.retry}>
                {rt('retry')}
              </button>
            </InfoCallout>
          ) : !shown ? (
            <p role="status">{qt('loading')}</p>
          ) : (
            <RequestsTable
              list={shown}
              busy={list.busy}
              closed={list.value?.view === 'closed'}
              markedId={query.markedId}
              onPage={(page) => setQuery({ ...query, page })}
              onAction={(kind, row) => setDialog({ kind, row })}
              empty={
                <div className="hub__empty">
                  <p className="hub__strong">{qt(`empty.${empty}.title`)}</p>
                  <p>{qt(`empty.${empty}.text`)}</p>
                  {empty === 'mine' ? (
                    <button type="button" className="button button--small" onClick={() => show(() => showView('open'))}>
                      {qt('empty.showOpen')}
                    </button>
                  ) : null}
                </div>
              }
            />
          )}
        </section>
      </div>
      {dialog?.kind === 'new' ? (
        <NewRequestDialog records={services.records} preparesUpdates={rights.startUpdate} onClose={() => setDialog(null)} onChosen={startFor} />
      ) : null}
      {dialog?.kind === 'ask' ? (
        <RequestRecordUpdateDialog crew={dialog.crew} today={today} service={services.updates} onClose={() => setDialog(null)} onSent={() => changed(ht('update.sent'))} />
      ) : null}
      {dialog?.kind === 'reassign' ? (
        <ReassignDialog
          row={dialog.row}
          assignable={options.value?.assignable ?? null}
          today={today}
          service={services.requests}
          onClose={(outdated) => {
            setDialog(null)
            if (outdated) setVersion((current) => current + 1)
          }}
          onDone={() => changed(qt('reassign.done'))}
        />
      ) : null}
      {dialog?.kind === 'fulfil' || dialog?.kind === 'cancel' ? (
        <CloseUpdateDialog
          close={{ how: dialog.kind, id: dialog.row.id, version: dialog.row.version }}
          service={services.updates}
          onClose={() => setDialog(null)}
          onDone={() => changed(ht(dialog.kind === 'cancel' ? 'update.cancelled' : 'update.fulfilled'))}
        />
      ) : null}
    </div>
  )
}
