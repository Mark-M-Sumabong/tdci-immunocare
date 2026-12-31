import { BadgeCheck } from 'lucide-react'
import { useState } from 'react'
import { useSession } from '../../../../auth/sessionContext.ts'
import { DataTable, type DataColumn } from '../../../../components/data/DataTable.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { PageHeader } from '../../../../components/layout/PageHeader.tsx'
import { FilterTabs } from '../../../../components/navigation/FilterTabs.tsx'
import { t } from '../../../../i18n/i18n.ts'
import { appPaths } from '../../../../routes/appRoute.ts'
import { formatDate } from '../../../../utils/format.ts'
import { formatMoment } from '../../../medical-requests/create/format.ts'
import { ApprovalsViews } from '../../../medical-requests/list/ApprovalsViews.tsx'
import { followLink } from '../../../medical-requests/list/followLink.ts'
import { useKept } from '../../../medical-requests/tracking/hub/useKept.ts'
import { recordRights } from '../../hub/recordRights.ts'
import { codeText, rt } from '../../hub/recordsText.ts'
import { apiDeploymentClearancesService, type DeploymentClearancesService } from '../../services/deploymentClearances.ts'
import { apiRecordUpdateServices, type RecordUpdateServices } from '../../services/index.ts'
import { ClearanceApprovals } from '../deploymentClearance/ClearanceApprovals.tsx'
import { clt } from '../deploymentClearance/clearanceText.ts'
import type { UpdateApprovalItem, UpdateStatus } from './types.ts'
import { upt } from './updateForm.ts'
import { UPDATE_STATUS_TONES } from './updateText.ts'
import '../../../medical-requests/list/MyRequestsPage.css'
import '../../create/CreateMedicalRecordWizard.css'

const SHOWN = ['pending', 'decided'] as const
type Shown = (typeof SHOWN)[number]

/**
 * `/medical-requests/approvals/crew-records` (C-9): the record updates and the deployment clearances that wait for the
 * user, and the last 50 of each they decided. Deciding happens on each one's own page, never from the list.
 */
export function RecordApprovalsPage({ services = apiRecordUpdateServices, clearances = apiDeploymentClearancesService }: { services?: RecordUpdateServices; clearances?: DeploymentClearancesService }) {
  const decides = recordRights(useSession().user.permissions).approveClearance
  const [shown, setShown] = useState<Shown>('pending')
  const { value, busy, error, retry } = useKept(shown, (signal) => services.updates.approvals(shown, signal).then((list) => ({ shown, list })))
  const officer = useKept(`${shown}-${decides}`, (signal) => (decides ? clearances.approvals(shown, signal).then((answer) => ({ shown, list: answer })) : Promise.resolve(null)))
  const waiting = value && (!decides || officer.value) ? value.list.pending + (officer.value?.list.pending ?? 0) : undefined
  // Only the answer to what is shown now: the two lists have different columns.
  const list = value?.shown === shown && !busy ? value.list : null
  return (
    <div className="my-requests approvals">
      <PageHeader title={t('medicalRequests.approvals.title')} icon={<BadgeCheck size={22} />} meta={<p className="my-requests__subtitle">{upt('approvals.subtitle')}</p>} />
      <ApprovalsViews active="crew-records" />
      <FilterTabs
        className="my-requests__tabs"
        tabs={SHOWN.map((id) => ({ id, label: upt(`approvals.show.${id}`), count: id === 'pending' ? waiting : undefined }))}
        activeId={shown}
        onChange={setShown}
        label={upt('approvals.showLabel')}
        countText={(count) => upt('approvals.waiting', { count })}
      />
      {decides ? (
        <>
          <ClearanceApprovals shown={shown} list={officer.value?.shown === shown && !officer.busy ? officer.value.list : null} error={officer.error} onRetry={officer.retry} />
          <h2 className="record-wizard__heading">{clt('approvals.updatesTitle')}</h2>
        </>
      ) : null}
      {error ? (
        <InfoCallout tone="danger" title={upt('approvals.loadFailed')}>
          <p>{error}</p>
          <button type="button" className="button button--small" onClick={retry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      ) : !list ? (
        <p className="my-requests__loading" role="status">
          {upt('approvals.loading')}
        </p>
      ) : (
        <>
          <p className="visually-hidden" role="status">
            {upt('approvals.count', { count: list.items.length })}
          </p>
          <DataTable
            rows={list.items}
            columns={approvalColumns(shown)}
            rowKey={(item) => item.id}
            caption={upt('approvals.caption')}
            empty={
              <>
                <p className="my-requests__empty-title">{upt(`approvals.empty.${shown}.title`)}</p>
                <p>{upt(`approvals.empty.${shown}.text`)}</p>
              </>
            }
          />
          {shown === 'decided' && list.items.length > 0 ? <p className="my-requests__muted">{upt('approvals.limit')}</p> : null}
        </>
      )}
    </div>
  )
}

const two = (first: string, second: string | null, overdue = false) => (
  <div className="my-requests__stack">
    <span>{first}</span>
    {second ? <span className={overdue ? 'my-requests__overdue' : 'my-requests__muted'}>{second}</span> : null}
  </div>
)

function approvalColumns(shown: Shown): readonly DataColumn<UpdateApprovalItem>[] {
  const header = (id: string) => upt(`approvals.columns.${id}`)
  return [
    {
      id: 'number',
      header: header('number'),
      primary: true,
      cell: (item) => {
        const path = appPaths.crewRecordUpdate(item.id)
        return (
          <a href={path} onClick={(event) => followLink(event, path)}>
            {item.number}
          </a>
        )
      },
    },
    { id: 'crew', header: header('crew'), cell: (item) => two(item.crewName, item.employeeNumber) },
    { id: 'change', header: header('change'), cell: (item) => two(codeText('actions.update.types', item.type), item.subject ?? upt('approvals.exam')) },
    { id: 'reason', header: header('reason'), cell: (item) => two(item.reasonName, codeText('actions.update.priorities', item.priority)) },
    { id: 'submitted', header: header('submitted'), cell: (item) => two(item.submittedByName ?? rt('none'), formatMoment(item.submittedAt)) },
    ...(shown === 'pending'
      ? [
          {
            id: 'due',
            header: header('due'),
            cell: (item: UpdateApprovalItem) =>
              two(
                item.dueAt ? formatMoment(item.dueAt) : rt('none'),
                item.overdue ? upt('approvals.overdue') : item.neededBy ? upt('approvals.neededBy', { date: formatDate(item.neededBy) }) : null,
                item.overdue,
              ),
          },
        ]
      : [
          { id: 'decided', header: header('decided'), cell: (item: UpdateApprovalItem) => (item.decidedAt ? formatMoment(item.decidedAt) : rt('none')) },
          {
            id: 'status',
            header: header('status'),
            cell: (item: UpdateApprovalItem) => <StatusBadge label={codeText('actions.update.statuses', item.status)} tone={UPDATE_STATUS_TONES[item.status as UpdateStatus] ?? 'neutral'} />,
          },
        ]),
  ]
}
