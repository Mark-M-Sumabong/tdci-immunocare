import { useRef, useState } from 'react'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import type { BulkDecisionService } from '../services/bulkDecisions.ts'
import type { ApprovalItem, BulkDecisionResult } from '../types.ts'
import { BulkItemList } from './BulkItemList.tsx'
import { classifyBulkProblem } from './bulkProblems.ts'
import { qt } from './queueText.ts'

export type BulkDialogProps = {
  items: readonly ApprovalItem[]
  service: BulkDecisionService
  onClose: () => void
  onDone: (result: BulkDecisionResult) => void
  /** No answer came back: the list is read again, as some may be decided. */
  onChanged: () => void
}

/** Confirms approving several requests, listing each. The key is kept while there is no answer, so trying again never decides twice. */
export function ApproveDialog({ items, service, onClose, onDone, onChanged }: BulkDialogProps) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const running = useRef(false)
  const key = useRef<string | null>(null)

  const submit = async () => {
    if (running.current) {
      return
    }
    running.current = true
    key.current ??= crypto.randomUUID()
    setBusy(true)
    setError(null)
    try {
      onDone(await service.decide({ action: 'approve', items: items.map(({ requestId, version }) => ({ requestId, version })), reason: null }, key.current))
    } catch (problem: unknown) {
      const outcome = classifyBulkProblem(problem)
      if (!outcome.keepKey) {
        key.current = null
      }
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
      title={qt('bulk.approve.title', { count: items.length })}
      description={<p>{qt('bulk.approve.text')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={qt('bulk.approve.submit')}
      busyLabel={qt('bulk.approve.busy')}
      cancelLabel={qt('bulk.cancel')}
      busy={busy}
      error={error}
    >
      <BulkItemList items={items} />
    </FormDialog>
  )
}
