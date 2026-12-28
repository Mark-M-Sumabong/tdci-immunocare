import type { ApprovalAction } from '../types.ts'

/** What the action bar needs to know of an item. */
export type ActionTarget = { requestId: number; allowedActions: readonly ApprovalAction[] }

export type BarState = {
  approve: boolean
  reject: boolean
  escalate: boolean
  details: boolean
  /** Only for one change step: it is decided on its own page (decision 4). */
  change: boolean
  /** Why some buttons are off (a key under `actions.hints`); null when nothing needs explaining. */
  hint: 'none' | 'bulk' | 'changes' | 'notAllowed' | 'several' | null
}

/** Each button is on only when every item allows it. The server checks every item again. */
export function barState(items: readonly ActionTarget[], canBulk: boolean): BarState {
  const all = (action: ApprovalAction) => items.length > 0 && items.every((item) => item.allowedActions.includes(action))
  const one = items.length === 1
  const decide = one || canBulk
  const approve = decide && all('approve')
  const reject = decide && all('reject')
  const hint =
    items.length === 0 ? 'none'
    : one ? null
    : !canBulk ? 'bulk'
    : items.some((item) => item.allowedActions.includes('open-change')) ? 'changes'
    : !approve || !reject ? 'notAllowed'
    : 'several'
  return { approve, reject, escalate: one && all('escalate'), details: one, change: one && all('open-change'), hint }
}
