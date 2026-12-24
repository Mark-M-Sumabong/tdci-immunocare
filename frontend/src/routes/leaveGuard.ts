/**
 * One page at a time can ask before it is left, e.g. an action page with unsaved changes. The guard gets `leave` and
 * calls it once the user agrees; not calling it keeps the page. Leaving for another site or closing the tab is the
 * browser's own question (`beforeunload`), which the page sets itself.
 */
export type LeaveGuard = (leave: () => void) => void

let current: LeaveGuard | null = null

/** Sets the guard; the returned function removes it, unless another page has set its own since. */
export function setLeaveGuard(guard: LeaveGuard): () => void {
  current = guard
  return () => {
    if (current === guard) {
      current = null
    }
  }
}

export function hasLeaveGuard(): boolean {
  return current !== null
}

/** Runs `leave` now, or once the page's guard lets go. The guard is asked once: agreeing removes it first. */
export function requestLeave(leave: () => void): void {
  const guard = current
  if (guard === null) {
    leave()
    return
  }
  guard(() => {
    if (current === guard) {
      current = null
    }
    leave()
  })
}
