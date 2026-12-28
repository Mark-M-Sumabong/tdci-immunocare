import { BadgeCheck } from 'lucide-react'
import { useCallback, useEffect, useState } from 'react'
import { hasPermission, Permission } from '../../../../auth/permissions.ts'
import { useSession } from '../../../../auth/sessionContext.ts'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { SuccessBanner } from '../../../../components/feedback/SuccessBanner.tsx'
import { PageHeader } from '../../../../components/layout/PageHeader.tsx'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import { rememberListAddress } from '../../../../routes/listReturn.ts'
import { DecisionDialog } from '../../detail/DecisionDialog.tsx'
import { ApprovalsViews } from '../../list/ApprovalsViews.tsx'
import { localToday } from '../../tracking/hub/hubQuery.ts'
import '../../tracking/hub/TeamRequestsHubPage.css'
import { useKept } from '../../tracking/hub/useKept.ts'
import { clt } from '../clarifications/clarificationText.ts'
import { SendClarificationDialog } from '../clarifications/SendClarificationDialog.tsx'
import { apiApprovalsServices, type ApprovalsServices } from '../services/index.ts'
import { MAX_BULK, type ApprovalItem, type BulkAction, type BulkDecisionResult } from '../types.ts'
import { ApprovalActionBar } from './ApprovalActionBar.tsx'
import { ApprovalFilters } from './ApprovalFilters.tsx'
import { ApprovalPreviewPanel } from './ApprovalPreviewPanel.tsx'
import { ApprovalsDashboardTiles } from './ApprovalsDashboardTiles.tsx'
import { ApprovalsTable } from './ApprovalsTable.tsx'
import { ApprovalTabs } from './ApprovalTabs.tsx'
import { ApproveDialog } from './ApproveDialog.tsx'
import { BulkResultDialog } from './BulkResultDialog.tsx'
import { hasQueueFilters, listQueryOf, QUEUE_SORTS, readQueueQuery, switchTab, writeQueueQuery, type QueueQuery } from './queueQuery.ts'
import { chooseItems, NOTHING_CHOSEN, openItemId, type QueueSelection } from './queueSelection.ts'
import { qt, statusBadge } from './queueText.ts'
import { RejectDialog } from './RejectDialog.tsx'
import './ApprovalsQueuePage.css'

/** `round`: the page's when the dialog opened, to know whether the list was read again since. */
type Deciding = { action: BulkAction; items: readonly ApprovalItem[]; round: number }

/**
 * `/medical-requests/approvals` for holders of view-approvals-queue (docs/architecture/medical-request-actions.md,
 * Part 3, Module B1): tiles, tabs, filters, the table with its preview, and the decisions. Everything shown is limited
 * to the user's scope by the server, which also checks every decision again.
 */
export function ApprovalsQueuePage({ services = apiApprovalsServices }: { services?: ApprovalsServices }) {
  const { user } = useSession()
  const canApprove = hasPermission(user.permissions, Permission.MedicalRequestsApprove)
  const canBulk = canApprove && hasPermission(user.permissions, Permission.MedicalRequestsBulkApprove)
  // The question goes into a conversation, which its sender must be able to read.
  const canClarify = canApprove && hasPermission(user.permissions, Permission.MedicalRequestsViewCommunication)
  const [query, setQuery] = useState<QueueQuery>(() => readQueueQuery(window.location.search))
  const [selection, setSelection] = useState<QueueSelection>(NOTHING_CHOSEN)
  const [selectionFull, setSelectionFull] = useState(false)
  const [open, setOpen] = useState<ApprovalItem | null>(null)
  const [deciding, setDeciding] = useState<Deciding | null>(null)
  const [clarifying, setClarifying] = useState<ApprovalItem | null>(null)
  const [results, setResults] = useState<{ action: BulkAction; items: readonly ApprovalItem[]; result: BulkDecisionResult } | null>(null)
  const [done, setDone] = useState<{ text: string; warning?: string; round: number } | null>(null)
  // Goes up after every decision: the tiles, the counts, the rows and the preview are then read again.
  const [round, setRound] = useState(0)

  // Replace, not push: filtering isn't a step Back should undo. Back to List on a request returns to this address.
  useEffect(() => {
    const search = writeQueueQuery(query)
    window.history.replaceState(null, '', `${appPaths.approvals}${search ? `?${search}` : ''}`)
    rememberListAddress('approvals', search)
  }, [query])

  const clearSelection = useCallback(() => {
    setSelection(NOTHING_CHOSEN)
    setSelectionFull(false)
  }, [])
  // Another list: what was chosen or open on the last one no longer applies.
  const showList = useCallback(
    (change: (current: QueueQuery) => QueueQuery) => {
      setQuery(change)
      clearSelection()
      setOpen(null)
      setDone(null)
    },
    [clearSelection],
  )
  const filter = useCallback((patch: Partial<QueueQuery>) => showList((current) => ({ ...current, ...patch, page: 1 })), [showList])

  const today = localToday()
  const listQuery = listQueryOf(query, today)
  const options = useKept('options', (signal) => services.queue.filterOptions(signal))
  const dashboard = useKept(String(round), (signal) => services.dashboard.get(round > 0, signal))
  const list = useKept(`${round}-${JSON.stringify(listQuery)}`, (signal) => services.queue.list(listQuery, signal))
  const shown = list.value

  // A page past the end (its requests were decided): the last one that has rows.
  const pageCount = shown ? Math.max(1, Math.ceil(shown.total / shown.pageSize)) : 1
  if (shown && !list.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }

  const latest = (item: ApprovalItem) => shown?.items.find((row) => row.itemKey === item.itemKey) ?? item
  const chosen = [...selection.values()].map(latest)

  const closePreview = () => {
    const key = open?.itemKey
    setOpen(null)
    // The panel returns the focus to the row that first opened it; the last one previewed is where the user is.
    window.setTimeout(() => (key === undefined ? undefined : document.getElementById(openItemId(key))?.focus()))
  }
  const readAgain = () => setRound((current) => current + 1)
  const decide = (action: BulkAction, items: readonly ApprovalItem[]) => {
    setDone(null)
    setDeciding({ action, items, round })
  }
  const clarify = (item: ApprovalItem) => {
    setDone(null)
    setClarifying(item)
  }
  const finish = () => {
    setDeciding(null)
    setClarifying(null)
    clearSelection()
    readAgain()
  }

  const one = deciding?.items.length === 1 ? deciding.items[0] : null
  const bulkDialog =
    deciding && !one
      ? {
          items: deciding.items,
          service: services.bulk,
          onClose: () => setDeciding(null),
          onChanged: readAgain,
          onDone: (result: BulkDecisionResult) => {
            setResults({ action: deciding.action, items: deciding.items, result })
            finish()
          },
        }
      : null
  const selectable = canApprove && (query.tab === 'pending' || query.tab === 'escalated' || query.tab === 'all')
  const pendingNow = shown && !list.busy && !hasQueueFilters(query) ? shown.counts.pending : null

  return (
    <div className="hub approvals-queue">
      <PageHeader title={qt('title')} icon={<BadgeCheck size={24} aria-hidden="true" />} />
      <p className="hub__subtitle">{qt('subtitle')}</p>
      <ApprovalsViews active="approvals" />

      <ApprovalsDashboardTiles dashboard={dashboard} pendingNow={pendingNow} query={query} today={today} onApply={(next) => showList(() => next)} />
      <ApprovalTabs active={query.tab} counts={shown?.counts ?? null} onTab={(tab) => showList((current) => switchTab(current, tab))} />

      <div className={`hub__layout${open ? ' hub__layout--open' : ''}`}>
        <div className="hub__main">
          <ApprovalFilters
            query={query}
            decided={query.tab === 'approved' || query.tab === 'rejected'}
            sort={{ value: query.sort, options: QUEUE_SORTS[query.tab], onChange: (sort) => filter({ sort }) }}
            today={today}
            options={options.value}
            optionsError={options.error !== null}
            onChange={filter}
          />
          {done ? (
            <div key={done.round}>
              <SuccessBanner title={done.text} />
              {done.warning ? (
                <InfoCallout tone="warning">
                  <p>{done.warning}</p>
                </InfoCallout>
              ) : null}
            </div>
          ) : null}
          {list.error ? (
            <InfoCallout tone="danger" title={qt('table.loadFailed')}>
              <p>{list.error}</p>
              <button type="button" className="button button--small" onClick={list.retry}>
                {qt('preview.retry')}
              </button>
            </InfoCallout>
          ) : !shown ? (
            <p role="status">{qt('table.loading')}</p>
          ) : (
            <ApprovalsTable
              list={shown}
              busy={list.busy}
              onPage={(page) => setQuery({ ...query, page })}
              selection={
                selectable
                  ? {
                      isSelected: (item) => selection.has(item.itemKey),
                      onChange: (rows, selected) => {
                        const next = chooseItems(selection, rows, selected)
                        setSelection(next.selection)
                        setSelectionFull(next.full)
                      },
                    }
                  : undefined
              }
              openKey={open?.itemKey ?? null}
              onOpen={setOpen}
              empty={<EmptyList query={query} />}
            />
          )}
          {/* With only a preview open, its own buttons are the ones to use. */}
          {selectable && shown && (selection.size > 0 || (shown.items.length > 0 && !open)) ? (
            <section className="approvals-queue__decide print-hidden" aria-label={qt('actions.label')}>
              {selection.size > 0 ? (
                <div className="hub__selection" role="status">
                  <span>{qt('selection.count', { count: selection.size })}</span>
                  <button type="button" className="button button--small" onClick={clearSelection}>
                    {qt('selection.clear')}
                  </button>
                  {selectionFull ? <span className="hub__problem">{qt('selection.full', { count: MAX_BULK })}</span> : null}
                </div>
              ) : null}
              <ApprovalActionBar items={chosen} canBulk={canBulk} onDecide={(action) => decide(action, chosen)} canClarify={canClarify} onClarify={() => clarify(chosen[0])} />
            </section>
          ) : null}
        </div>
        {open ? (
          <ApprovalPreviewPanel
            item={latest(open)}
            round={round}
            services={services}
            onDecide={(action, item) => decide(action, [item])}
            canClarify={canClarify}
            onClarify={clarify}
            onClose={closePreview}
          />
        ) : null}
      </div>

      {deciding && one ? (
        <DecisionDialog
          decision={deciding.action}
          requestId={one.requestId}
          requestNumber={one.requestNumber}
          // After a conflict the list is read again; the next attempt is about what it shows now.
          version={round > deciding.round && !list.busy ? latest(one).version : one.version}
          service={services.requests}
          onClose={() => setDeciding(null)}
          onDecided={() => {
            setDone({ text: qt(deciding.action === 'approve' ? 'done.approved' : 'done.rejected', { number: one.requestNumber }), round })
            finish()
          }}
          onChanged={readAgain}
          onOpenDocuments={() => navigate(appPaths.requestTab(one.requestId, 'documents', 'approvals'))}
        />
      ) : null}
      {clarifying ? (
        <SendClarificationDialog
          request={clarifying}
          badge={<StatusBadge {...statusBadge(latest(clarifying).status)} />}
          services={services.clarify}
          canAttach={hasPermission(user.permissions, Permission.MedicalRequestsPostMessage)}
          onClose={() => setClarifying(null)}
          onSent={(saved) => {
            setDone({ text: clt('done.sent', { number: clarifying.requestNumber }), warning: saved.looksClinical ? clt('done.looksClinical') : undefined, round })
            finish()
          }}
          onDraft={(what) => {
            setDone({ text: clt(what === 'saved' ? 'done.draftElsewhere' : 'done.discarded', { number: clarifying.requestNumber }), round })
            finish()
          }}
          onChanged={readAgain}
        />
      ) : null}
      {bulkDialog && deciding?.action === 'approve' ? <ApproveDialog {...bulkDialog} /> : null}
      {bulkDialog && deciding?.action === 'reject' ? <RejectDialog {...bulkDialog} /> : null}
      {results ? <BulkResultDialog {...results} onClose={() => setResults(null)} /> : null}
    </div>
  )
}

function EmptyList({ query }: { query: QueueQuery }) {
  const key = hasQueueFilters(query) ? 'filtered' : query.tab === 'pending' ? 'pending' : 'other'
  return (
    <div className="hub__empty">
      <p className="hub__strong">{qt(`empty.${key}.title`)}</p>
      <p>{qt(`empty.${key}.text`)}</p>
    </div>
  )
}
