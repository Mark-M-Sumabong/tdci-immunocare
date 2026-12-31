import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { SuccessBanner } from '../../../../components/feedback/SuccessBanner.tsx'
import { KeyValueCard } from '../../../../components/layout/KeyValueCard.tsx'
import { formatMoment } from '../../../medical-requests/create/format.ts'
import { codeText, rt } from '../../hub/recordsText.ts'
import { UpdateCrewCard } from '../recordUpdate/RequestDetailsStep.tsx'
import { clt, dayText, officerText, statusBadge } from './clearanceText.ts'
import type { Clearance } from './types.ts'
import { ApprovalProgress } from './ValidateApproveStep.tsx'

/** Step 5: an issued clearance, or how it ended. */
export function CompleteStep({ clearance, justIssued }: { clearance: Clearance; justIssued: boolean }) {
  const { approval, number, verificationCode, restrictions, revoked } = clearance
  const badge = statusBadge(clearance)
  return (
    <div className="record-update__result">
      <Outcome clearance={clearance} justIssued={justIssued} />
      <UpdateCrewCard crew={clearance.crew} />
      <div className="record-wizard__cards">
        <KeyValueCard
          title={clt('complete.information')}
          emptyValue={rt('none')}
          rows={[
            ...(number ? [{ id: 'number', label: clt('complete.number'), value: number }] : []),
            ...(verificationCode ? [{ id: 'code', label: clt('complete.code'), value: verificationCode }] : []),
            { id: 'status', label: clt('complete.status'), value: <StatusBadge label={badge.label} tone={badge.tone} /> },
            { id: 'from', label: clt('details.validFrom'), value: dayText(clearance.validFrom) },
            { id: 'until', label: clt('details.validUntil'), value: dayText(clearance.validUntil) },
            ...(clearance.issuedAt
              ? [
                  { id: 'issuedAt', label: clt('complete.issuedAt'), value: formatMoment(clearance.issuedAt) },
                  { id: 'issuedBy', label: clt('complete.issuedBy'), value: clearance.issuedByName },
                  { id: 'notified', label: clt('complete.notified'), value: toldText(clearance) },
                ]
              : []),
            ...(restrictions ? [{ id: 'restrictions', label: clt('details.restrictions'), value: restrictions }] : []),
            ...(revoked?.note ? [{ id: 'note', label: clt('approve.note'), value: revoked.note }] : []),
          ]}
          footer={clearance.replacesId && number ? <p className="hub__muted">{clt('complete.replaces')}</p> : undefined}
        />
        <KeyValueCard
          title={clt('deployment.title')}
          emptyValue={rt('none')}
          rows={[
            { id: 'type', label: clt('deployment.type'), value: codeText('actions.clearance.types', clearance.deploymentType) },
            { id: 'vessel', label: clt('deployment.vessel'), value: clearance.vessel },
            { id: 'position', label: clt('deployment.position'), value: clearance.position },
            { id: 'join', label: clt('deployment.joinDate'), value: dayText(clearance.joinDate) },
            { id: 'end', label: clt('deployment.endDate'), value: dayText(clearance.endDate) },
            { id: 'by', label: clt('complete.preparedBy'), value: clearance.createdByName },
            ...(approval?.decision === 'approved' ? [{ id: 'approved', label: clt('complete.approvedBy'), value: officerText(approval.officerName, approval.officerTitle) }] : []),
          ]}
        />
      </div>
      {clearance.submittedAt ? <ApprovalProgress clearance={clearance} /> : null}
    </div>
  )
}

/** Only who prepared it can tell them, so everybody else reads whom to ask. */
function toldText({ notified, actions, validity, createdByName }: Clearance): string {
  if (notified) return formatMoment(notified)
  const waits = !actions.notify && createdByName && (validity === 'valid' || validity === 'not-yet-valid')
  return waits ? clt('complete.notNotifiedBy', { by: createdByName }) : clt('complete.notNotified')
}

function Outcome({ clearance, justIssued }: { clearance: Clearance; justIssued: boolean }) {
  const { status, validity, revoked, approval } = clearance
  if (status === 'issued' && (validity === 'valid' || validity === 'not-yet-valid')) {
    return justIssued ? <SuccessBanner title={clt('complete.issued')} message={clt('complete.issuedText', { number: clearance.number ?? '' })} /> : null
  }
  const [kind, options] =
    status === 'rejected'
      ? ['rejected', { reason: approval?.reasonName ?? rt('none') }]
      : status === 'withdrawn'
        ? ['withdrawn', {}]
        : status === 'revoked'
          ? ['revoked', { by: revoked?.byName ?? rt('none'), date: revoked ? formatMoment(revoked.at) : '', reason: revoked?.reasonName ?? rt('none') }]
          : validity === 'expired'
            ? ['expired', { date: dayText(clearance.validUntil) }]
            : ['invalid', {}]
  return (
    <InfoCallout tone={status === 'withdrawn' ? 'info' : 'danger'} title={clt(`complete.${kind as string}`)}>
      <p>{clt(`complete.${kind as string}Text`, options as Record<string, string>)}</p>
    </InfoCallout>
  )
}
