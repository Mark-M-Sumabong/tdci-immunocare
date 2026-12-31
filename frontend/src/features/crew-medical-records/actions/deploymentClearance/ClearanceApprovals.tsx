import { DataTable, type DataColumn } from '../../../../components/data/DataTable.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { appPaths } from '../../../../routes/appRoute.ts'
import { formatMoment } from '../../../medical-requests/create/format.ts'
import { followLink } from '../../../medical-requests/list/followLink.ts'
import { codeText, rt } from '../../hub/recordsText.ts'
import { clt, dayText, statusBadge } from './clearanceText.ts'
import './deploymentClearance.css'
import type { ClearanceApprovalItem, ClearanceApprovals as ApprovalList } from './types.ts'

type Shown = 'pending' | 'decided'
type ClearanceApprovalsProps = { shown: Shown; list: ApprovalList | null; error: string | null; onRetry: () => void }

/** The clearances that wait for the user as the chosen officer, or that they decided. Deciding is on the clearance's own page. */
export function ClearanceApprovals({ shown, list, error, onRetry }: ClearanceApprovalsProps) {
  return (
    <section aria-label={clt('approvals.title')} className="clearance__approvals">
      <h2 className="record-wizard__heading">{clt('approvals.title')}</h2>
      {error ? (
        <InfoCallout tone="danger" title={clt('approvals.loadFailed')}>
          <p>{error}</p>
          <button type="button" className="button button--small" onClick={onRetry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      ) : !list ? (
        <p className="my-requests__loading" role="status">
          {clt('approvals.loading')}
        </p>
      ) : (
        <DataTable
          rows={list.items}
          columns={columns(shown)}
          rowKey={(item) => item.id}
          caption={clt('approvals.caption')}
          empty={
            <>
              <p className="my-requests__empty-title">{clt(`approvals.empty.${shown}.title`)}</p>
              <p>{clt(`approvals.empty.${shown}.text`)}</p>
            </>
          }
        />
      )}
    </section>
  )
}

const two = (first: string, second: string | null, overdue = false) => (
  <div className="my-requests__stack">
    <span>{first}</span>
    {second ? <span className={overdue ? 'my-requests__overdue' : 'my-requests__muted'}>{second}</span> : null}
  </div>
)

function columns(shown: Shown): readonly DataColumn<ClearanceApprovalItem>[] {
  const header = (id: string) => clt(`approvals.columns.${id}`)
  return [
    {
      id: 'crew',
      header: header('crew'),
      primary: true,
      cell: (item) => {
        const path = appPaths.crewClearance(item.id)
        return (
          <div className="my-requests__stack">
            <a href={path} onClick={(event) => followLink(event, path)}>
              {item.crewName}
            </a>
            <span className="my-requests__muted">{item.employeeNumber}</span>
          </div>
        )
      },
    },
    {
      id: 'deployment',
      header: header('deployment'),
      cell: (item) => two(codeText('actions.clearance.types', item.deploymentType), clt('approvals.joining', { vessel: item.vessel ?? rt('none'), date: dayText(item.joinDate) })),
    },
    { id: 'validUntil', header: header('validUntil'), cell: (item) => dayText(item.validUntil) },
    { id: 'submitted', header: header('submitted'), cell: (item) => two(item.submittedByName ?? rt('none'), formatMoment(item.submittedAt)) },
    ...(shown === 'pending'
      ? [
          {
            id: 'due',
            header: header('due'),
            cell: (item: ClearanceApprovalItem) => two(item.dueAt ? formatMoment(item.dueAt) : rt('none'), item.overdue ? clt('approvals.overdue') : null, item.overdue),
          },
        ]
      : [
          { id: 'decided', header: header('decided'), cell: (item: ClearanceApprovalItem) => (item.decidedAt ? formatMoment(item.decidedAt) : rt('none')) },
          {
            id: 'status',
            header: header('status'),
            cell: (item: ClearanceApprovalItem) => {
              const badge = statusBadge({ status: item.status, validity: null })
              return <StatusBadge label={badge.label} tone={badge.tone} />
            },
          },
        ]),
  ]
}
