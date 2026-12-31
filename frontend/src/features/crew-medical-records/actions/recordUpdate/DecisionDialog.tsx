import { useRef, useState } from 'react'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../../components/form/TextareaWithCounter.tsx'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import { ApiProblem } from '../../../medical-requests/services/http.ts'
import { useKept } from '../../../medical-requests/tracking/hub/useKept.ts'
import { ct } from '../../create/wizardText.ts'
import type { RecordUpdatesService } from '../../services/recordUpdates.ts'
import type { RecordUpdate } from './types.ts'
import { upt } from './updateForm.ts'
import { fieldErrorsOf, updateProblem } from './updateProblem.ts'

export type Decision = 'approve' | 'reject' | 'withdraw'

type DecisionDialogProps = {
  decision: Decision
  update: RecordUpdate
  service: RecordUpdatesService
  onClose: () => void
  onDone: (update: RecordUpdate) => void
}

const NOTE_LENGTH = 500

/** Approves, rejects or withdraws one update. Each is final. */
export function DecisionDialog({ decision, update, service, onClose, onDone }: DecisionDialogProps) {
  const rejecting = decision === 'reject'
  const reasons = useKept(rejecting ? 'reasons' : 'none', (signal) => (rejecting ? service.approvals('pending', signal).then((list) => list.rejectionReasons) : Promise.resolve([])))
  const [reasonCode, setReasonCode] = useState('')
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [missing, setMissing] = useState<string | undefined>()
  const [problem, setProblem] = useState<string | null>(null)
  // The same key until there is an answer, so a retry after a lost one never decides twice.
  const key = useRef<string | null>(null)

  const submit = async () => {
    if (rejecting && !reasonCode) {
      setMissing(upt('errors.rejection'))
      return
    }
    setBusy(true)
    setProblem(null)
    key.current ??= crypto.randomUUID()
    const typed = note.trim() || null
    try {
      onDone(
        await (decision === 'approve'
          ? service.approve(update.id, update.version, typed, key.current)
          : rejecting
            ? service.reject(update.id, update.version, reasonCode, typed, key.current)
            : service.withdraw(update.id, update.version)),
      )
    } catch (error) {
      if (error instanceof ApiProblem && error.kind !== 'unavailable') key.current = null
      const fields = fieldErrorsOf(error)
      setBusy(false)
      setMissing(fields?.reasonCode?.[0])
      setProblem(fields ? (fields.note?.[0] ?? (fields.reasonCode ? null : updateProblem(error).text)) : updateProblem(error).text)
    }
  }
  return (
    <FormDialog
      title={upt(`decide.${decision}`)}
      description={upt(`decide.${decision}Text`, { number: update.number })}
      submitLabel={upt(`decide.${decision}`)}
      cancelLabel={upt('decide.cancel')}
      busyLabel={upt('decide.busy')}
      tone={decision === 'approve' ? 'primary' : 'danger'}
      busy={busy}
      error={problem ?? reasons.error}
      submitDisabled={rejecting && !reasons.value}
      onClose={onClose}
      onSubmit={() => void submit()}
    >
      {rejecting ? (
        <SelectField
          id="rejectionReason"
          label={upt('decide.reason')}
          placeholder={upt('decide.chooseReason')}
          required
          requiredText={ct('required')}
          disabled={busy}
          options={(reasons.value ?? []).map((reason) => ({ value: reason.code, label: reason.name }))}
          value={reasonCode}
          onChange={(code) => {
            key.current = null
            setMissing(undefined)
            setReasonCode(code)
          }}
          error={missing}
        />
      ) : null}
      {decision === 'withdraw' ? null : (
        <TextareaWithCounter
          id="decisionNote"
          label={upt('decide.note')}
          rows={3}
          maxLength={NOTE_LENGTH}
          disabled={busy}
          value={note}
          onChange={(typed) => {
            key.current = null
            setNote(typed)
          }}
        />
      )}
    </FormDialog>
  )
}
