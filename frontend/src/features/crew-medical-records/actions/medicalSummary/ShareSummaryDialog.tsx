import { useState } from 'react'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import { SelectableCardGroup } from '../../../../components/form/SelectableCardGroup.tsx'
import { useKept } from '../../../medical-requests/tracking/hub/useKept.ts'
import type { SummariesService } from '../../services/summaries.ts'
import { st, summaryProblem } from './summaryText.ts'
import { MAX_RECIPIENTS, type SummaryRecipient } from './types.ts'

type ShareSummaryDialogProps = {
  id: number
  number: string
  service: Pick<SummariesService, 'recipients' | 'share'>
  onClose: () => void
  onShared: (count: number) => void
}

/** Shares a summary with colleagues who can view the record. It never leaves the system. */
export function ShareSummaryDialog({ id, number, service, onClose, onShared }: ShareSummaryDialogProps) {
  const recipients = useKept('recipients', (signal) => service.recipients(id, signal))
  const [chosen, setChosen] = useState<string[]>([])
  const [busy, setBusy] = useState(false)
  const [wrong, setWrong] = useState<string | undefined>()
  const [problem, setProblem] = useState<string | null>(null)

  const share = async () => {
    if (chosen.length === 0 || chosen.length > MAX_RECIPIENTS) {
      setWrong(st(chosen.length === 0 ? 'share.missing' : 'share.tooMany', { count: MAX_RECIPIENTS }))
      return
    }
    setBusy(true)
    setProblem(null)
    try {
      onShared(await service.share(id, chosen.map(Number)))
    } catch (error) {
      setBusy(false)
      setProblem(summaryProblem(error))
    }
  }
  return (
    <FormDialog
      title={st('share.title')}
      description={st('share.text', { number })}
      submitLabel={st('share.submit')}
      cancelLabel={st('cancel')}
      busyLabel={st('share.busy')}
      busy={busy}
      error={problem ?? recipients.error}
      submitDisabled={!recipients.value?.some((user) => !user.shared)}
      onClose={onClose}
      onSubmit={() => void share()}
    >
      {recipients.value ? (
        <Recipients
          users={recipients.value}
          chosen={chosen}
          error={wrong}
          disabled={busy}
          onChange={(next) => {
            setChosen(next)
            setWrong(undefined)
          }}
        />
      ) : recipients.error ? null : (
        <p role="status">{st('share.loading')}</p>
      )}
    </FormDialog>
  )
}

type RecipientsProps = { users: readonly SummaryRecipient[]; chosen: string[]; error?: string; disabled?: boolean; onChange: (chosen: string[]) => void }

export function Recipients({ users, chosen, error, disabled, onChange }: RecipientsProps) {
  if (users.length === 0) return <p>{st('share.nobody')}</p>
  return (
    <SelectableCardGroup
      multiple
      name="summaryRecipients"
      label={st('share.with')}
      columns={1}
      className="summary-share"
      value={chosen}
      error={error}
      disabled={disabled}
      onChange={onChange}
      options={users.map((user) => ({
        value: String(user.id),
        label: user.name,
        description: st(user.shared ? 'share.already' : user.clinical ? 'share.clinical' : 'share.statusOnly'),
        disabled: user.shared,
      }))}
    />
  )
}
