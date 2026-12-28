import { BadgeCheck } from 'lucide-react'
import { useEffect, useState } from 'react'
import { DataTable, type DataColumn } from '../../../components/data/DataTable.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { PageHeader } from '../../../components/layout/PageHeader.tsx'
import { FilterTabs } from '../../../components/navigation/FilterTabs.tsx'
import { t } from '../../../i18n/i18n.ts'
import { appPaths } from '../../../routes/appRoute.ts'
import { rememberListAddress } from '../../../routes/listReturn.ts'
import { formatMoment } from '../create/format.ts'
import { describeProblem } from '../services/http.ts'
import {
  apiApprovalChanges,
  CHANGES_SHOWN,
  DECIDED_LIMIT,
  decidedPath,
  readShown,
  waitingPath,
  type ApprovalChanges,
  type ApprovalChangesService,
  type ChangesShown,
  type DecidedChange,
  type WaitingChange,
} from './approvalChanges.ts'
import { ApprovalsViews } from './ApprovalsViews.tsx'
import { followLink } from './followLink.ts'
import './MyRequestsPage.css'

/** A text under `medicalRequests.approvals.changes.*`. */
function ct(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.approvals.changes.${key}`, options)
}

/** The answer and what it answers; the last failure. */
type Load = { kind: 'loading' } | { kind: 'loaded'; shown: ChangesShown; list: ApprovalChanges } | { kind: 'failed'; message: string }

type ApprovalChangesPageProps = {
  /** Also offers the queue of new requests. */
  canApprove: boolean
  /** The Approvals queue is the other view (medical-request-actions.md, X-15). */
  canViewQueue?: boolean
  service?: ApprovalChangesService
}

/**
 * `/medical-requests/approvals/changes`: the approval steps and escalations waiting for the user, and their past
 * decisions (medical-request-actions.md, section 16). Deciding happens on the change's own page, never from the list (P5).
 */
export function ApprovalChangesPage({ canApprove, canViewQueue = false, service = apiApprovalChanges }: ApprovalChangesPageProps) {
  const [shown, setShown] = useState<ChangesShown>(() => readShown(window.location.search))
  const [load, setLoad] = useState<Load>({ kind: 'loading' })
  const [retries, setRetries] = useState(0)

  // Kept in the address, so Back to Approvals returns to it. Replace, not push: it is a filter, not a step.
  useEffect(() => {
    const query = shown === 'decided' ? 'show=decided' : ''
    window.history.replaceState(null, '', `${appPaths.approvalChanges}${query ? `?${query}` : ''}`)
    rememberListAddress('changes', query)
  }, [shown])

  useEffect(() => {
    const controller = new AbortController()
    service(shown, controller.signal).then(
      (list) => setLoad({ kind: 'loaded', shown, list }),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setLoad({ kind: 'failed', message: describeProblem(error) })
        }
      },
    )
    return () => controller.abort()
  }, [service, shown, retries])

  // Only the answer to what is shown now: the two lists have different columns.
  const list = load.kind === 'loaded' && load.shown === shown ? load.list : null

  return (
    <div className="my-requests approvals">
      <PageHeader
        title={t('medicalRequests.approvals.title')}
        icon={<BadgeCheck size={22} />}
        meta={<p className="my-requests__subtitle">{ct('subtitle')}</p>}
      />
      {canApprove || canViewQueue ? <ApprovalsViews active="changes" queue={canViewQueue} /> : null}
      <FilterTabs
        className="my-requests__tabs"
        tabs={CHANGES_SHOWN.map((id) => ({ id, label: ct(`show.${id}`), count: id === 'pending' && shown === id ? list?.pending.length : undefined }))}
        activeId={shown}
        onChange={setShown}
        label={ct('showLabel')}
        countText={(count) => ct('count', { count })}
      />
      {load.kind === 'failed' ? (
        <InfoCallout tone="danger" title={ct('loadFailed')}>
          <p>{load.message}</p>
          <button
            type="button"
            className="button button--small"
            onClick={() => {
              setLoad({ kind: 'loading' })
              setRetries((count) => count + 1)
            }}
          >
            {t('medicalRequests.list.retry')}
          </button>
        </InfoCallout>
      ) : list === null ? (
        <p className="my-requests__loading" role="status">
          {ct('loading')}
        </p>
      ) : (
        <>
          <p className="visually-hidden" role="status">
            {ct('count', { count: shown === 'pending' ? list.pending.length : list.decided.length })}
          </p>
          {shown === 'pending' ? (
            <DataTable
              rows={list.pending}
              columns={waitingColumns()}
              rowKey={(item) => item.changeRequestId}
              caption={ct('captions.pending')}
              empty={<Empty shown="pending" />}
            />
          ) : (
            <>
              <DataTable
                rows={list.decided}
                columns={decidedColumns()}
                rowKey={(item) => `${item.instanceId}:${item.level}`}
                caption={ct('captions.decided')}
                empty={<Empty shown="decided" />}
              />
              {list.decided.length > 0 ? <p className="my-requests__muted">{ct('decidedLimit', { count: DECIDED_LIMIT })}</p> : null}
            </>
          )}
        </>
      )}
    </div>
  )
}

function Empty({ shown }: { shown: ChangesShown }) {
  return (
    <>
      <p className="my-requests__empty-title">{ct(`empty.${shown}.title`)}</p>
      <p>{ct(`empty.${shown}.text`)}</p>
    </>
  )
}

function RequestLink({ href, number }: { href: string; number: string }) {
  return (
    <a href={href} onClick={(event) => followLink(event, href)}>
      {number}
    </a>
  )
}

const kindText = (kind: WaitingChange['kind']) => t(`medicalRequests.actions.kinds.${kind}`)

/** Built when shown, so the texts come from the current language. */
function waitingColumns(): readonly DataColumn<WaitingChange>[] {
  return [
    { id: 'request', header: ct('columns.request'), primary: true, cell: (item) => <RequestLink href={waitingPath(item)} number={item.requestNumber} /> },
    { id: 'crew', header: ct('columns.crew'), cell: (item) => <span className="my-requests__strong">{item.crewName}</span> },
    {
      id: 'change',
      header: ct('columns.change'),
      cell: (item) => (
        <div className="my-requests__stack">
          <span>{kindText(item.kind)}</span>
          <span className="my-requests__muted">{ct(`asks.${item.ask}`, { level: item.level })}</span>
        </div>
      ),
    },
    { id: 'reason', header: ct('columns.reason'), cell: (item) => <span>{item.reasonName ?? '—'}</span> },
    {
      id: 'submitted',
      header: ct('columns.submitted'),
      cell: (item) => (
        <div className="my-requests__stack">
          <span>{item.submittedByName ?? t('medicalRequests.approvals.unknownRequester')}</span>
          {item.submittedAt ? <span className="my-requests__muted">{formatMoment(item.submittedAt)}</span> : null}
        </div>
      ),
    },
    {
      id: 'due',
      header: ct('columns.due'),
      cell: (item) => (
        <div className="my-requests__stack">
          <span>{formatMoment(item.dueAt)}</span>
          {item.overdue ? <span className="my-requests__overdue">{ct('overdue')}</span> : null}
        </div>
      ),
    },
  ]
}

function decidedColumns(): readonly DataColumn<DecidedChange>[] {
  return [
    { id: 'request', header: ct('columns.request'), primary: true, cell: (item) => <RequestLink href={decidedPath(item)} number={item.requestNumber} /> },
    { id: 'crew', header: ct('columns.crew'), cell: (item) => <span className="my-requests__strong">{item.crewName}</span> },
    {
      id: 'change',
      header: ct('columns.change'),
      cell: (item) => (
        <div className="my-requests__stack">
          <span>{kindText(item.kind)}</span>
          <span className="my-requests__muted">{ct('level', { level: item.level })}</span>
        </div>
      ),
    },
    {
      id: 'decision',
      header: ct('columns.decision'),
      cell: (item) => (
        <StatusBadge label={t(`medicalRequests.actions.approval.status.${item.decision}`)} tone={item.decision === 'Rejected' ? 'danger' : 'success'} />
      ),
    },
    { id: 'decided', header: ct('columns.decided'), cell: (item) => <span>{formatMoment(item.decidedAt)}</span> },
  ]
}
