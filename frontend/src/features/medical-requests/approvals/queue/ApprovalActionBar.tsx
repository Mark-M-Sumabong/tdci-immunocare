import { Check, ExternalLink, MessageCircleQuestionMark, TrendingUp, X } from 'lucide-react'
import { useId } from 'react'
import { pageOfKind } from '../../detail/actions/actionPages.ts'
import { appPaths, navigate, type RequestOrigin } from '../../../../routes/appRoute.ts'
import type { ApprovalItem, BulkAction } from '../types.ts'
import { barState } from './itemActions.ts'
import { qt } from './queueText.ts'

type ApprovalActionBarProps = {
  /** The selected rows, or the one previewed. */
  items: readonly ApprovalItem[]
  canBulk: boolean
  onDecide: (action: BulkAction) => void
  /** The user may ask for clarifications: they also read communication, where the conversation is. */
  canClarify?: boolean
  onClarify?: () => void
  /** The list the request's page returns to. */
  origin?: RequestOrigin
  /** In the preview: shorter, and without the buttons its item never has. */
  compact?: boolean
}

/**
 * What to do with the selected rows, or with the previewed request. A button is on only when every item allows its
 * action. A change is decided on its own page.
 */
export function ApprovalActionBar({ items, canBulk, onDecide, canClarify = false, onClarify, origin = 'approvals', compact = false }: ApprovalActionBarProps) {
  const hintId = useId()
  const state = barState(items, canBulk, canClarify)
  const only = items.length === 1 ? items[0] : null
  const hint = state.hint
  return (
    <div className={`approvals-bar${compact ? ' approvals-bar--compact' : ''} print-hidden`} role="group" aria-label={qt(compact ? 'actions.previewLabel' : 'actions.label')}>
      <div className="approvals-bar__buttons">
        {state.change && only && only.kind !== 'NewRequest' ? (
          <button
            type="button"
            className="button button--primary"
            onClick={() => navigate(appPaths.requestAction(only.requestId, pageOfKind(only.kind as Exclude<typeof only.kind, 'NewRequest'>), origin))}
          >
            <Check size={16} aria-hidden="true" />
            {qt('actions.change')}
          </button>
        ) : compact && !state.approve ? null : (
          <>
            <button type="button" className="button button--primary" disabled={!state.approve} aria-describedby={hint ? hintId : undefined} onClick={() => onDecide('approve')}>
              <Check size={16} aria-hidden="true" />
              {qt('actions.approve')}
            </button>
            <button type="button" className="button button--danger" disabled={!state.reject} aria-describedby={hint ? hintId : undefined} onClick={() => onDecide('reject')}>
              <X size={16} aria-hidden="true" />
              {qt('actions.reject')}
            </button>
            {canClarify ? (
              <button type="button" className="button" disabled={!state.clarify} aria-describedby={hint ? hintId : undefined} onClick={onClarify}>
                <MessageCircleQuestionMark size={16} aria-hidden="true" />
                {qt('actions.clarify')}
              </button>
            ) : null}
          </>
        )}
        {compact && !state.escalate ? null : (
          <button
            type="button"
            className="button"
            disabled={!state.escalate}
            onClick={() => (only ? navigate(appPaths.requestAction(only.requestId, 'escalate', origin)) : undefined)}
          >
            <TrendingUp size={16} aria-hidden="true" />
            {qt('actions.escalate')}
          </button>
        )}
        <button type="button" className="button" disabled={!state.details} onClick={() => (only ? navigate(appPaths.request(only.requestId, origin)) : undefined)}>
          <ExternalLink size={16} aria-hidden="true" />
          {qt('actions.details')}
        </button>
      </div>
      {hint ? (
        <p id={hintId} className="hub__muted hub__note">
          {qt(`actions.hints.${hint}`)}
        </p>
      ) : null}
    </div>
  )
}
