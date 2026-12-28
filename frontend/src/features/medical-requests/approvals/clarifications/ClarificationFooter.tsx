import { FilePenLine, Reply, Undo2 } from 'lucide-react'
import type { ApprovalItem, BulkAction, ClarificationItem } from '../types.ts'
import { ApprovalActionBar } from '../queue/ApprovalActionBar.tsx'
import { clt } from './clarificationText.ts'

type ClarificationFooterProps = {
  item: ClarificationItem
  /** The conversation it belongs to is loaded, so it can be answered. */
  ready: boolean
  canClarify: boolean
  onSend: () => void
  onRespond: () => void
  onWithdraw: () => void
  onDecide: (action: BulkAction, request: ApprovalItem) => void
}

/** What the user may do now with the clarification shown: continue a draft, answer, withdraw, or decide the request. */
export function ClarificationFooter({ item, ready, canClarify, onSend, onRespond, onWithdraw, onDecide }: ClarificationFooterProps) {
  const can = (action: ClarificationItem['allowedActions'][number]) => item.allowedActions.includes(action)
  const own = can('edit-draft') || can('respond') || can('withdraw')
  return (
    <>
      {own ? (
        <div className="clarification-actions" role="group" aria-label={clt('actions.label')}>
          {can('edit-draft') ? (
            <button type="button" className="button button--primary" onClick={onSend}>
              <FilePenLine size={16} aria-hidden="true" />
              {clt('actions.continueDraft')}
            </button>
          ) : null}
          {can('respond') ? (
            <button type="button" className="button button--primary" disabled={!ready} onClick={onRespond}>
              <Reply size={16} aria-hidden="true" />
              {clt('actions.respond')}
            </button>
          ) : null}
          {can('withdraw') ? (
            <button type="button" className="button" onClick={onWithdraw}>
              <Undo2 size={16} aria-hidden="true" />
              {clt('actions.withdraw')}
            </button>
          ) : null}
        </div>
      ) : null}
      <ApprovalActionBar
        compact
        items={[item.request]}
        canBulk={false}
        canClarify={canClarify && !can('edit-draft')}
        origin="clarifications"
        onDecide={(action) => onDecide(action, item.request)}
        onClarify={onSend}
      />
    </>
  )
}
