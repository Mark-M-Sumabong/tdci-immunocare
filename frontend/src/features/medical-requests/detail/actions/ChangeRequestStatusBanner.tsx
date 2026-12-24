import { useState } from 'react'
import { Undo2 } from 'lucide-react'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { formatMoment } from '../../create/format.ts'
import { ConfirmCommandDialog } from './ConfirmCommandDialog.tsx'
import { at, bannerTone } from './actionText.ts'
import type { ChangeRequestService } from './changeRequestService.ts'
import type { ChangeRequest } from './types.ts'

type ChangeRequestStatusBannerProps = {
  changeRequest: ChangeRequest
  service: ChangeRequestService
  onWithdrawn: () => void
  onChanged: () => void
}

/** Where a submitted change stands, who submitted it and when, with Withdraw while the server allows it (an escalation's is in the footer). */
export function ChangeRequestStatusBanner({ changeRequest, service, onWithdrawn, onChanged }: ChangeRequestStatusBannerProps) {
  const [withdrawing, setWithdrawing] = useState(false)
  const { kind, status, submittedAt, submittedByName, finishedAt } = changeRequest
  const overdue = changeRequest.escalation?.overdue === true
  return (
    <InfoCallout
      tone={overdue ? 'danger' : bannerTone(status)}
      title={at(`banner.status.${overdue ? 'Overdue' : status === 'Applied' && !changeRequest.approval ? 'AppliedNow' : status}`, { kind: at(`kinds.${kind}`) })}
    >
      <p>
        {[
          submittedAt
            ? submittedByName
              ? at('banner.submitted', { name: submittedByName, time: formatMoment(submittedAt) })
              : at('banner.submittedUnknown', { time: formatMoment(submittedAt) })
            : null,
          finishedAt ? at('banner.finished', { time: formatMoment(finishedAt) }) : null,
          status === 'PendingApproval' || status === 'Rejected' || status === 'Withdrawn' ? at('banner.unchanged') : null,
        ]
          .filter(Boolean)
          .join(' ')}
      </p>
      {kind !== 'Escalation' && changeRequest.allowedActions.includes('withdraw') ? (
        <button type="button" className="button button--small print-hidden" onClick={() => setWithdrawing(true)}>
          <Undo2 size={14} aria-hidden="true" />
          {at('banner.withdraw')}
        </button>
      ) : null}
      {withdrawing ? (
        <ConfirmCommandDialog
          texts="withdraw"
          tone="danger"
          send={() => service.withdraw(changeRequest.id, changeRequest.version)}
          onClose={() => setWithdrawing(false)}
          onDone={() => {
            setWithdrawing(false)
            onWithdrawn()
          }}
          onChanged={onChanged}
        />
      ) : null}
    </InfoCallout>
  )
}
