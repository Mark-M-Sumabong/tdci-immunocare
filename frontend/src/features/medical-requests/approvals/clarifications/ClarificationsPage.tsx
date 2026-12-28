import { ArrowLeft, MessageCircleQuestionMark } from 'lucide-react'
import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { hasPermission, Permission } from '../../../../auth/permissions.ts'
import { useSession } from '../../../../auth/sessionContext.ts'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { SuccessBanner } from '../../../../components/feedback/SuccessBanner.tsx'
import { PageHeader } from '../../../../components/layout/PageHeader.tsx'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import { listAddress, rememberListAddress } from '../../../../routes/listReturn.ts'
import { DecisionDialog } from '../../detail/DecisionDialog.tsx'
import '../../detail/tabs/communication/communicationTab.css'
import { ApprovalsViews } from '../../list/ApprovalsViews.tsx'
import { localToday } from '../../tracking/hub/hubQuery.ts'
import '../../tracking/hub/TeamRequestsHubPage.css'
import { useKept } from '../../tracking/hub/useKept.ts'
import { ApprovalFilters } from '../queue/ApprovalFilters.tsx'
import '../queue/ApprovalsQueuePage.css'
import { hasQueueFilters, QUEUE_SORTS, writeQueueQuery } from '../queue/queueQuery.ts'
import { statusBadge } from '../queue/queueText.ts'
import { apiApprovalsServices, type ApprovalsServices } from '../services/index.ts'
import type { ApprovalItem, BulkAction, ClarificationItem, ClarificationRound, ClarificationSaved } from '../types.ts'
import { ClarificationDetailsPanel } from './ClarificationDetailsPanel.tsx'
import { ClarificationRecommendationCard } from './ClarificationRecommendationCard.tsx'
import './clarifications.css'
import {
  clarificationsListQuery,
  isClarificationTab,
  openClarificationId,
  pageCounts,
  queueCountsQuery,
  readClarificationsQuery,
  writeClarificationsQuery,
  type ClarificationsQuery,
  type PageTab,
} from './clarificationsQuery.ts'
import { ClarificationsTable } from './ClarificationsTable.tsx'
import { ClarificationSummaryCard } from './ClarificationSummaryCard.tsx'
import { ClarificationTabs } from './ClarificationTabs.tsx'
import { clt } from './clarificationText.ts'
import { ClarificationTiles } from './ClarificationTiles.tsx'
import { RespondToClarificationDialog } from './RespondToClarificationDialog.tsx'
import { SendClarificationDialog } from './SendClarificationDialog.tsx'
import { WithdrawClarificationDialog } from './WithdrawClarificationDialog.tsx'

/** `round` of a decision: the page's when the dialog opened, to know whether the list was read again since. */
type Acting =
  | { what: 'send'; item: ClarificationItem }
  | { what: 'respond'; item: ClarificationItem; answering: ClarificationRound }
  | { what: 'withdraw'; item: ClarificationItem }
  | { what: BulkAction; item: ClarificationItem; request: ApprovalItem; round: number }

/**
 * `/medical-requests/approvals/clarifications` (docs/architecture/medical-request-actions.md, Part 3, Module D1): the
 * questions asked about new requests, for whoever asks and whoever answers. Its tabs and tiles also lead to the queue's
 * own lists, for whoever has the queue.
 */
export function ClarificationsPage({ services = apiApprovalsServices }: { services?: ApprovalsServices }) {
  const { user } = useSession()
  const canApprove = hasPermission(user.permissions, Permission.MedicalRequestsApprove)
  const canAttach = hasPermission(user.permissions, Permission.MedicalRequestsPostMessage)
  const queue = hasPermission(user.permissions, Permission.MedicalRequestsViewApprovalsQueue)
  const [query, setQuery] = useState<ClarificationsQuery>(() => readClarificationsQuery(window.location.search))
  const [open, setOpen] = useState<ClarificationItem | null>(null)
  const [acting, setActing] = useState<Acting | null>(null)
  const [done, setDone] = useState<{ text: string; warning: string | null; round: number } | null>(null)
  // Goes up after every action: the counts, the figures, the rows and the details are then read again.
  const [round, setRound] = useState(0)

  // Replace, not push: filtering isn't a step Back should undo. Back to List on a request returns to this address.
  useEffect(() => {
    const search = writeClarificationsQuery(query)
    window.history.replaceState(null, '', `${appPaths.clarifications}${search ? `?${search}` : ''}`)
    rememberListAddress('clarifications', search)
  }, [query])

  const showList = useCallback((patch: Partial<ClarificationsQuery>) => {
    setQuery((current) => ({ ...current, ...patch, page: 1 }))
    setOpen(null)
    setDone(null)
  }, [])

  const today = localToday()
  const listQuery = clarificationsListQuery(query, today)
  const queueQuery = queueCountsQuery(query, today)
  const options = useKept(`options-${queue}`, (signal) => (queue ? services.queue.filterOptions(signal) : Promise.resolve(null)))
  const list = useKept(`${round}-${JSON.stringify(listQuery)}`, (signal) => services.clarify.clarifications.list(listQuery, signal))
  const queueCounts = useKept(`${queue}-${round}-${JSON.stringify(queueQuery)}`, (signal) =>
    queue ? services.queue.list(queueQuery, signal).then((value) => value.counts) : Promise.resolve(null),
  )
  const dashboard = useKept(String(round), (signal) => services.clarify.clarifications.dashboard(round > 0, signal))
  const shown = list.value
  const counts = pageCounts(shown?.counts ?? null, queueCounts.value)

  // A page past the end (its clarifications were answered): the last one that has rows.
  const pageCount = shown ? Math.max(1, Math.ceil(shown.total / shown.pageSize)) : 1
  if (shown && !list.busy && query.page > pageCount) {
    setQuery({ ...query, page: pageCount })
  }

  const latest = (item: ClarificationItem) => shown?.items.find((row) => row.clarificationId === item.clarificationId) ?? item
  const openRequest = open && canApprove ? open.request.requestId : null
  const summary = useKept(`${openRequest}-${round}`, (signal) => (openRequest === null ? Promise.resolve(null) : services.approval.summary(openRequest, signal)))
  const checks = summary.value && summary.value.requestId === openRequest ? summary.value.checks : null

  const goTo = (tab: PageTab | 'all') => {
    if (isClarificationTab(tab)) {
      showList({ tab })
      return
    }
    const search = writeQueueQuery({ ...query, tab, sort: QUEUE_SORTS[tab][0], page: 1 })
    navigate(`${appPaths.approvals}${search ? `?${search}` : ''}`)
  }
  const closeDetails = () => {
    const id = open?.clarificationId
    setOpen(null)
    window.setTimeout(() => (id === undefined ? undefined : document.getElementById(openClarificationId(id))?.focus()))
  }
  const readAgain = () => setRound((current) => current + 1)
  const start = (next: Acting) => {
    setDone(null)
    setActing(next)
  }
  /** The clarification has moved to another list, so its details close. */
  const finish = (key: string, number: string, saved?: ClarificationSaved) => {
    setDone({ text: clt(`done.${key}`, { number }), warning: saved?.looksClinical ? clt('done.looksClinical') : null, round })
    setActing(null)
    setOpen(null)
    readAgain()
  }
  const close = () => setActing(null)

  const crumbs = [
    { id: 'team', label: clt('breadcrumbs.team'), href: listAddress('team') },
    { id: 'approvals', label: clt('breadcrumbs.approvals'), href: listAddress('approvals') },
    { id: 'clarifications', label: clt('title') },
  ]

  return (
    <div className="hub approvals-queue">
      <PageHeader
        title={clt('title')}
        icon={<MessageCircleQuestionMark size={24} aria-hidden="true" />}
        breadcrumbs={crumbs}
        breadcrumbLabel={clt('breadcrumbs.label')}
        onNavigate={navigate}
      />
      <p className="hub__subtitle">{clt('subtitle')}</p>
      <ApprovalsViews active="clarifications" />

      <ClarificationTiles active={query.tab} counts={counts} busy={list.busy || queueCounts.busy} queue={queue} queueFailed={queueCounts.error !== null} onOpen={goTo} />
      <ClarificationTabs active={query.tab} counts={counts} queue={queue} onTab={goTo} />

      <div className={`hub__layout${open ? ' hub__layout--open' : ''}`}>
        <div className="hub__main">
          <ApprovalFilters query={query} today={today} options={options.value} optionsError={options.error !== null} onChange={showList} />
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
            <InfoCallout tone="danger" title={clt('table.loadFailed')}>
              <p>{list.error}</p>
              <button type="button" className="button button--small" onClick={list.retry}>
                {clt('send.retry')}
              </button>
            </InfoCallout>
          ) : !shown ? (
            <p role="status">{clt('table.loading')}</p>
          ) : (
            <ClarificationsTable
              tab={query.tab}
              list={shown}
              busy={list.busy}
              onPage={(page) => setQuery({ ...query, page })}
              openId={open?.clarificationId ?? null}
              onOpen={setOpen}
              empty={<EmptyList query={query} />}
            />
          )}
          <div className="clarification-side">
            {checks ? <ClarificationRecommendationCard checks={checks} /> : null}
            <ClarificationSummaryCard dashboard={dashboard} />
          </div>
          <footer className="clarification-actions print-hidden">
            <button type="button" className="button" onClick={() => navigate(listAddress('approvals'))}>
              <ArrowLeft size={16} aria-hidden="true" />
              {clt('actions.back')}
            </button>
          </footer>
        </div>
        {open ? (
          <ClarificationDetailsPanel
            item={latest(open)}
            round={round}
            services={services}
            canClarify={canApprove}
            onSend={(item) => start({ what: 'send', item })}
            onRespond={(item, answering) => start({ what: 'respond', item, answering })}
            onWithdraw={(item) => start({ what: 'withdraw', item })}
            onDecide={(what, request) => start({ what, item: latest(open), request, round })}
            onClose={closeDetails}
          />
        ) : null}
      </div>

      {acting ? (
        <ActingDialog
          acting={acting}
          version={acting.what === 'approve' || acting.what === 'reject' ? (round > acting.round && !list.busy ? latest(acting.item).request.version : acting.request.version) : 0}
          services={services}
          canAttach={canAttach}
          onClose={close}
          onFinish={finish}
          onChanged={readAgain}
        />
      ) : null}
    </div>
  )
}

type ActingDialogProps = {
  acting: Acting
  /** The request's, for a decision. */
  version: number
  services: ApprovalsServices
  canAttach: boolean
  onClose: () => void
  onFinish: (key: string, number: string, saved?: ClarificationSaved) => void
  onChanged: () => void
}

function ActingDialog({ acting, version, services, canAttach, onClose, onFinish, onChanged }: ActingDialogProps): ReactNode {
  const { requestId, requestNumber, status } = acting.item.request
  switch (acting.what) {
    case 'send':
      return (
        <SendClarificationDialog
          request={acting.item.request}
          badge={<StatusBadge {...statusBadge(status)} />}
          services={services.clarify}
          canAttach={canAttach}
          onClose={onClose}
          onSent={(saved) => onFinish('sent', requestNumber, saved)}
          onDraft={(what) => onFinish(what === 'saved' ? 'draft' : 'discarded', requestNumber)}
          onChanged={onChanged}
        />
      )
    case 'respond':
      return (
        <RespondToClarificationDialog
          requestId={requestId}
          requestNumber={requestNumber}
          round={acting.answering}
          services={services.clarify}
          onClose={onClose}
          onAnswered={(saved) => onFinish('answered', requestNumber, saved)}
          onChanged={onChanged}
        />
      )
    case 'withdraw':
      return (
        <WithdrawClarificationDialog
          requestId={requestId}
          clarification={{ id: acting.item.clarificationId, version: acting.item.version }}
          service={services.clarify.clarifications}
          onClose={onClose}
          onWithdrawn={() => onFinish('withdrawn', requestNumber)}
          onChanged={onChanged}
        />
      )
    default:
      return (
        <DecisionDialog
          decision={acting.what}
          requestId={requestId}
          requestNumber={requestNumber}
          // After a conflict the list is read again; the next attempt is about what it shows now.
          version={version}
          service={services.requests}
          onClose={onClose}
          onDecided={() => onFinish(acting.what === 'approve' ? 'approved' : 'rejected', requestNumber)}
          onChanged={onChanged}
          onOpenDocuments={() => navigate(appPaths.requestTab(requestId, 'documents', 'clarifications'))}
        />
      )
  }
}

function EmptyList({ query }: { query: ClarificationsQuery }) {
  const filtered = hasQueueFilters(query)
  return (
    <div className="hub__empty">
      <p className="hub__strong">{clt(filtered ? 'empty.filtered.title' : `empty.${query.tab}.title`)}</p>
      <p>{clt(filtered ? 'empty.filtered.text' : `empty.${query.tab}.text`)}</p>
    </div>
  )
}
