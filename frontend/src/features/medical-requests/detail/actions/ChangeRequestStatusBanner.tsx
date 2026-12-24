import { useRef, useState } from 'react'
import { Undo2 } from 'lucide-react'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { formatMoment } from '../../create/format.ts'
import { classifyActionProblem } from './actionProblems.ts'
import { at, bannerTone } from './actionText.ts'
import type { ChangeRequestService } from './changeRequestService.ts'
import type { ChangeRequest } from './types.ts'

type ChangeRequestStatusBannerProps = {
  changeRequest: ChangeRequest
  service: ChangeRequestService
  onWithdrawn: () => void
  onChanged: () => void
}

/** Where a submitted change stands, who submitted it and when, with Withdraw while the server allows it. */
export function ChangeRequestStatusBanner({ changeRequest, service, onWithdrawn, onChanged }: ChangeRequestStatusBannerProps) {
  const [withdrawing, setWithdrawing] = useState(false)
  const { status, submittedAt, submittedByName, finishedAt } = changeRequest
  return (
    <InfoCallout tone={bannerTone(status)} title={at(`banner.status.${status === 'Applied' && !changeRequest.approval ? 'AppliedNow' : status}`, { kind: at(`kinds.${changeRequest.kind}`) })}>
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
      {changeRequest.allowedActions.includes('withdraw') ? (
        <button type="button" className="button button--small print-hidden" onClick={() => setWithdrawing(true)}>
          <Undo2 size={14} aria-hidden="true" />
          {at('banner.withdraw')}
        </button>
      ) : null}
      {withdrawing ? (
        <WithdrawDialog
          changeRequest={changeRequest}
          service={service}
          onClose={() => setWithdrawing(false)}
          onWithdrawn={() => {
            setWithdrawing(false)
            onWithdrawn()
          }}
          onChanged={onChanged}
        />
      ) : null}
    </InfoCallout>
  )
}

type WithdrawDialogProps = Omit<ChangeRequestStatusBannerProps, 'changeRequest'> & {
  changeRequest: Pick<ChangeRequest, 'id' | 'version'>
  onClose: () => void
}

function WithdrawDialog({ changeRequest, service, onClose, onWithdrawn, onChanged }: WithdrawDialogProps) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const running = useRef(false)

  const submit = async () => {
    if (running.current) {
      return
    }
    running.current = true
    setBusy(true)
    setError(null)
    try {
      await service.withdraw(changeRequest.id, changeRequest.version)
      onWithdrawn()
    } catch (problem: unknown) {
      const outcome = classifyActionProblem(problem, [])
      setError(outcome.message)
      if (outcome.changed) {
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  return (
    <FormDialog
      title={at('withdraw.title')}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={at('withdraw.submit')}
      busyLabel={at('withdraw.busy')}
      cancelLabel={at('withdraw.cancel')}
      busy={busy}
      error={error}
      tone="danger"
    >
      <p>{at('withdraw.text')}</p>
    </FormDialog>
  )
}
