import type { ReactNode } from 'react'

type LaterButtonProps = {
  children: ReactNode
  /** Why it can't be used now: the tooltip, also read by screen readers. */
  why: string
}

/** A button that can't be used now. It keeps its place in the tab order, so its reason can be reached by keyboard. */
export function LaterButton({ children, why }: LaterButtonProps) {
  return (
    <button type="button" className="button records__later" aria-disabled="true" title={why}>
      {children}
      <span className="visually-hidden"> ({why})</span>
    </button>
  )
}
