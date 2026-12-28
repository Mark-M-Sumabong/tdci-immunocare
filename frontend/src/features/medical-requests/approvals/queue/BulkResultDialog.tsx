import { Dialog } from '../../../../components/Dialog.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import type { ApprovalItem, BulkAction, BulkDecisionResult } from '../types.ts'
import { qt, resultBadge, resultReason } from './queueText.ts'

type BulkResultDialogProps = {
  action: BulkAction
  items: readonly ApprovalItem[]
  result: BulkDecisionResult
  onClose: () => void
}

/** What became of each request, with the reason for those that weren't decided. */
export function BulkResultDialog({ action, items, result, onClose }: BulkResultDialogProps) {
  const { decided, skipped, failed } = result.counts
  return (
    <Dialog
      title={qt('results.title')}
      onClose={onClose}
      actions={
        <button type="button" className="button button--primary" onClick={onClose}>
          {qt('results.close')}
        </button>
      }
    >
      <p className="hub__strong">{qt('results.summary', { decided, skipped, failed })}</p>
      <ul className="approvals-items" aria-label={qt('results.list')} tabIndex={0}>
        {result.results.map((one) => {
          const item = items.find((candidate) => candidate.requestId === one.requestId)
          const reason = resultReason(one)
          return (
            <li key={one.requestId}>
              <span className="hub__stack">
                <span className="hub__strong">{item?.requestNumber ?? `#${one.requestId}`}</span>
                {item ? <span className="hub__muted">{item.crew.name}</span> : null}
                {reason ? <span>{reason}</span> : null}
              </span>
              <StatusBadge {...resultBadge(one, action)} />
            </li>
          )
        })}
      </ul>
    </Dialog>
  )
}
