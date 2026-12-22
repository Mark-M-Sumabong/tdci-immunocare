import type { ReactNode } from 'react'
import { formatMoney, type Money } from '../../utils/money.ts'
import './MoneyText.css'

type MoneyTextProps = {
  /** The amount as the API sent it; null when there is none yet (e.g. actual costs before billing). */
  money: Money | null
  /** Shown for null: by default "—", hidden from screen readers, so the caller's hint or label says why. */
  empty?: ReactNode
  className?: string
}

/**
 * An amount in the en-PH style ("₱8,200.00"), digits as the server sent them (section 17.1, C7): no arithmetic, no
 * rounding. Tabular figures, so amounts line up in columns.
 */
export function MoneyText({ money, empty, className }: MoneyTextProps) {
  const classes = `money-text${className ? ` ${className}` : ''}`
  if (money === null) {
    return <span className={`${classes} money-text--empty`}>{empty ?? <span aria-hidden="true">—</span>}</span>
  }

  return <span className={classes}>{formatMoney(money)}</span>
}
