import { RotateCcw } from 'lucide-react'
import { KeyValueCard } from '../../../../../components/layout/KeyValueCard.tsx'
import { ApprovalProgress } from '../ApprovalProgress.tsx'
import { ChangeRequestStatusBanner } from '../ChangeRequestStatusBanner.tsx'
import { at } from '../actionText.ts'
import type { ChangeRequestService } from '../changeRequestService.ts'
import type { ChangeRequest, StepDecision } from '../types.ts'
import { useChangeReasons, useRejectionReasons } from '../useChangeRequest.ts'

type ReopenSectionProps = {
  changeRequest: ChangeRequest
  service: ChangeRequestService
  onDecided: (decision: StepDecision) => void
  onWithdrawn: () => void
  onChanged: () => void
}

/** A reopening, above the cancellation it follows: where it stands, why it was asked for, and its approval. */
export function ReopenSection({ changeRequest, service, onDecided, onWithdrawn, onChanged }: ReopenSectionProps) {
  const reasons = useChangeReasons('reopen', true, service)
  const rejections = useRejectionReasons(changeRequest.approval !== null, service)
  const { reasonCode, reasonText } = changeRequest
  const reason = reasons.state.kind === 'loaded' ? reasons.state.value.find((candidate) => candidate.code === reasonCode)?.name : undefined
  return (
    <>
      <ChangeRequestStatusBanner changeRequest={changeRequest} service={service} onWithdrawn={onWithdrawn} onChanged={onChanged} />
      <KeyValueCard
        title={at('reopen.detailsTitle')}
        titleIcon={<RotateCcw size={18} aria-hidden="true" />}
        rows={[
          { id: 'reason', label: at('reopen.reason'), value: reason ?? reasonCode },
          { id: 'justification', label: at('reopen.note'), value: reasonText },
        ]}
      />
      {changeRequest.approval ? (
        <ApprovalProgress
          title={at('reopen.approvalTitle')}
          approval={changeRequest.approval}
          reasons={rejections.state.kind === 'loaded' ? rejections.state.value : null}
          reasonsError={rejections.state.kind === 'error' ? rejections.state.message : null}
          service={service}
          onDecided={onDecided}
          onChanged={onChanged}
        />
      ) : null}
    </>
  )
}
