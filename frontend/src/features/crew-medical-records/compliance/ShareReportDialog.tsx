import { useState } from 'react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { describeProblem } from '../../medical-requests/services/http.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import type { ComplianceService } from '../services/compliance.ts'
import { ct } from './complianceText.ts'
import { PeoplePicker } from './PeoplePicker.tsx'
import { MAX_RECIPIENTS, type ComplianceScope } from './types.ts'

type ShareReportDialogProps = {
  scope: ComplianceScope
  scopeText: string | null
  service: Pick<ComplianceService, 'recipients' | 'share'>
  onClose: () => void
  onShared: (count: number) => void
}

/** Tells colleagues who can already open the report. Nothing leaves the system. */
export function ShareReportDialog({ scope, scopeText, service, onClose, onShared }: ShareReportDialogProps) {
  const people = useKept('recipients', (signal) => service.recipients(signal))
  const [chosen, setChosen] = useState<string[]>([])
  const [wrong, setWrong] = useState(false)
  const [problem, setProblem] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const share = async () => {
    if (chosen.length === 0 || chosen.length > MAX_RECIPIENTS) {
      setWrong(true)
      return
    }
    setBusy(true)
    setProblem(null)
    try {
      await service.share(chosen.map(Number), scope)
      onShared(chosen.length)
    } catch (error) {
      setBusy(false)
      setProblem(describeProblem(error))
    }
  }
  return (
    <FormDialog
      title={ct('share.title')}
      description={
        <>
          <p>{ct('share.intro')}</p>
          <p className="hub__strong">{ct('review.scope', { scope: scopeText ?? ct('review.everything') })}</p>
        </>
      }
      onSubmit={() => void share()}
      onClose={onClose}
      submitLabel={ct('share.submit')}
      cancelLabel={ct('review.cancel')}
      busyLabel={ct('share.busy')}
      busy={busy}
      error={problem ?? people.error}
      submitDisabled={!people.value?.length}
    >
      {people.value ? (
        <PeoplePicker
          name="complianceRecipients"
          label={ct('share.with')}
          people={people.value}
          empty={ct('share.nobody')}
          chosen={chosen}
          error={wrong ? ct('share.missing') : undefined}
          disabled={busy}
          onChange={(next) => {
            setChosen(next)
            setWrong(false)
          }}
        />
      ) : people.error ? null : (
        <p role="status">{ct('share.loading')}</p>
      )}
    </FormDialog>
  )
}
