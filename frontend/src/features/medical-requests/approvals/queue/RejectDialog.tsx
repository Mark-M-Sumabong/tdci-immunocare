import { ReasonDialog } from '../../detail/ReasonDialog.tsx'
import type { BulkDecisionResult } from '../types.ts'
import type { BulkDialogProps } from './ApproveDialog.tsx'
import { BulkItemList } from './BulkItemList.tsx'
import { classifyBulkProblem } from './bulkProblems.ts'
import { qt } from './queueText.ts'

/** Rejects several requests with one reason, which is recorded on each. */
export function RejectDialog({ items, service, onClose, onDone, onChanged }: BulkDialogProps) {
  return (
    <ReasonDialog<BulkDecisionResult>
      title={qt('bulk.reject.title', { count: items.length })}
      description={
        <>
          <p>{qt('bulk.reject.text')}</p>
          <BulkItemList items={items} />
        </>
      }
      submitLabel={qt('bulk.reject.submit')}
      busyLabel={qt('bulk.reject.busy')}
      tone="danger"
      text={{ label: qt('bulk.reject.reason'), field: 'reason', required: true, missing: qt('bulk.reject.reasonMissing') }}
      submit={({ text }, key) => service.decide({ action: 'reject', items: items.map(({ requestId, version }) => ({ requestId, version })), reason: text }, key)}
      classify={classifyBulkProblem}
      onClose={onClose}
      onDone={onDone}
      onChanged={onChanged}
    />
  )
}
