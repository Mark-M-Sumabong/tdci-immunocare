import { useState } from 'react'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../../components/form/TextareaWithCounter.tsx'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import { useKept } from '../../../medical-requests/tracking/hub/useKept.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import type { DeploymentClearancesService } from '../../services/deploymentClearances.ts'
import { MAX_NOTE } from './clearanceForm.ts'
import { clearanceFieldErrors, clearanceProblem, clt } from './clearanceText.ts'
import type { Clearance } from './types.ts'

export type ClearanceDecision = 'approve' | 'reject' | 'withdraw' | 'revoke'

type ClearanceDialogProps = {
  decision: ClearanceDecision
  clearance: Clearance
  service: DeploymentClearancesService
  onClose: () => void
  onDone: (clearance: Clearance) => void
}

/** Approves, rejects, withdraws or revokes one clearance. Each is final. */
export function ClearanceDialog({ decision, clearance, service, onClose, onDone }: ClearanceDialogProps) {
  const needsReason = decision === 'reject' || decision === 'revoke'
  const reasons = useKept(needsReason ? 'reasons' : 'none', (signal) => (needsReason ? service.reasons(signal) : Promise.resolve(null)))
  const offered = (decision === 'reject' ? reasons.value?.rejectionReasons : reasons.value?.revocationReasons) ?? []
  const [reasonCode, setReasonCode] = useState('')
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [problem, setProblem] = useState<string | null>(null)

  const submit = async () => {
    const { id, version } = clearance
    const typed = note.trim() || null
    if (needsReason && (!reasonCode || (reasonCode === 'other' && !typed))) {
      setErrors(reasonCode ? { note: [clt('errors.note')] } : { reasonCode: [clt('errors.reason')] })
      return
    }
    setBusy(true)
    setProblem(null)
    setErrors({})
    try {
      onDone(
        await (decision === 'approve'
          ? service.approve(id, version, typed)
          : decision === 'reject'
            ? service.reject(id, version, reasonCode, typed)
            : decision === 'revoke'
              ? service.revoke(id, version, reasonCode, typed)
              : service.withdraw(id, version)),
      )
    } catch (error) {
      const fields = clearanceFieldErrors(error)
      setBusy(false)
      setErrors(fields ?? {})
      if (!fields?.reasonCode && !fields?.note) setProblem(clearanceProblem(error).text)
    }
  }
  return (
    <FormDialog
      title={clt(`actions.${decision}`)}
      description={clt(`decide.${decision}Text`, { name: clearance.crew.name, number: clearance.number ?? '' })}
      submitLabel={clt(`actions.${decision}`)}
      cancelLabel={clt('decide.cancel')}
      busyLabel={clt('decide.busy')}
      tone={decision === 'approve' ? 'primary' : 'danger'}
      busy={busy}
      error={problem ?? reasons.error}
      submitDisabled={needsReason && !reasons.value}
      onClose={onClose}
      onSubmit={() => void submit()}
    >
      {needsReason ? (
        <SelectField
          id="clearanceReason"
          label={clt('decide.reason')}
          placeholder={clt('decide.chooseReason')}
          required
          requiredText={clt('required')}
          disabled={busy}
          options={offered.map((reason) => ({ value: reason.code, label: reason.name }))}
          value={reasonCode}
          onChange={(code) => {
            setReasonCode(code)
            setErrors({})
          }}
          error={errors.reasonCode?.[0]}
        />
      ) : null}
      {decision === 'withdraw' ? null : (
        <TextareaWithCounter
          id="clearanceNote"
          label={clt('decide.note')}
          rows={3}
          maxLength={MAX_NOTE}
          required={reasonCode === 'other'}
          requiredText={clt('required')}
          disabled={busy}
          hint={clt('decide.noteHint')}
          value={note}
          onChange={(typed) => {
            setNote(typed)
            setErrors({})
          }}
          error={errors.note?.[0]}
        />
      )}
    </FormDialog>
  )
}
