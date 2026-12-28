import { FormDialog } from '../../../../components/FormDialog.tsx'
import type { ClarificationsService } from '../services/clarifications.ts'
import { clt } from './clarificationText.ts'
import { useClarificationCommand } from './useClarificationCommand.ts'

type WithdrawClarificationDialogProps = {
  requestId: number
  clarification: { id: number; version: number }
  service: ClarificationsService
  onClose: () => void
  onWithdrawn: () => void
  onChanged: () => void
}

/** Takes an unanswered question back, after a yes. */
export function WithdrawClarificationDialog({ requestId, clarification, service, onClose, onWithdrawn, onChanged }: WithdrawClarificationDialogProps) {
  const { busy, problem, run } = useClarificationCommand([], onChanged)
  return (
    <FormDialog
      title={clt('withdraw.title')}
      onSubmit={() => void run('withdraw', (key) => service.withdraw(requestId, clarification.id, clarification.version, key), onWithdrawn)}
      onClose={onClose}
      submitLabel={clt('withdraw.submit')}
      busyLabel={clt('withdraw.busy')}
      cancelLabel={clt('withdraw.cancel')}
      busy={busy !== null}
      error={problem?.message}
      tone="danger"
    >
      <p>{clt('withdraw.text')}</p>
    </FormDialog>
  )
}
