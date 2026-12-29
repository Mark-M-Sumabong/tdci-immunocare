import { useState } from 'react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { describeProblem } from '../../medical-requests/services/http.ts'
import type { RecordUpdateRequestService } from '../services/recordUpdateRequests.ts'
import { ht } from './recordsText.ts'

/** Which open update request to end, and how. */
export type CloseUpdate = { how: 'cancel' | 'fulfil'; id: number; version: number }

type CloseUpdateDialogProps = { close: CloseUpdate; service: RecordUpdateRequestService; onClose: () => void; onDone: () => void }

export function CloseUpdateDialog({ close, service, onClose, onDone }: CloseUpdateDialogProps) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const cancelling = close.how === 'cancel'
  const submit = async () => {
    setBusy(true)
    setError(null)
    try {
      await service[close.how](close.id, close.version)
      onDone()
    } catch (problem) {
      setBusy(false)
      setError(describeProblem(problem))
    }
  }
  return (
    <FormDialog
      title={ht(cancelling ? 'update.cancelRequest' : 'update.fulfil')}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={ht(cancelling ? 'update.cancelRequest' : 'update.fulfil')}
      cancelLabel={ht('update.keep')}
      busy={busy}
      error={error}
      tone={cancelling ? 'danger' : 'primary'}
    >
      <p>{ht(cancelling ? 'update.cancelText' : 'update.fulfilText')}</p>
    </FormDialog>
  )
}
